/*
 * Author: Zaphyk
 * Date: 12/02/2016
 * Time: 05:45 a.m.
 *
 */

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Numerics;
using Hedra.Core;
using Hedra.Engine.Management;
using Hedra.Engine.Player;
using Hedra.Engine.Rendering.Core;
using Hedra.Engine.Windowing;
using Hedra.Game;
using Hedra.Numerics;
using Hedra.Rendering.Particles;

namespace Hedra.Engine.Rendering.Particles
{
    public class ParticleSystem : IRenderable, IDisposable, ITickable
    {
        public const int MaxParticleCount = 15000;
        private static readonly Shader Shader = Shader.Build("Shaders/Particle.vert", "Shaders/Particle.frag");
        private readonly object _lock = new object();

        private readonly List<Particle3D> _particles;
        private int _particlesInMemory;
        private VBO<Vector4> _particleVbo;
        private ParticleVAO _vao;


        public ParticleSystem() : this(Vector3.Zero)
        {
        }

        public ParticleSystem(Vector3 Position)
        {
            this.Position = Position;
            _particles = new List<Particle3D>();
            ParticleCreator.Load();
            Executer.ExecuteOnMainThread(delegate
            {
                BuildBuffers();

                DrawManager.ParticleRenderer.Add(this);
                BackgroundUpdater.Add(this);
            });
        }

        public bool Disposed { get; private set; }
        public int MaxParticles { get; set; } = MaxParticleCount;
        public Vector3 Position { get; set; }
        public Vector3 Direction { get; set; }
        public Vector4 Color { get; set; }
        public float ParticleLifetime { get; set; }
        public float GravityEffect { get; set; }
        public Vector3 PositionErrorMargin { get; set; }
        public Vector3 ScaleErrorMargin { get; set; }
        public Vector3 Scale { get; set; }
        public bool RandomRotation { get; set; } = true;
        public ParticleShape Shape { get; set; } = ParticleShape.Square;
        public float ConeAngle { get; set; }
        public float ConeSpeed { get; set; } = 1;
        public bool Grayscale { get; set; }
        public bool VariateUniformly { get; set; }
        public bool HasMultipleOutputs { get; set; }
        public bool Enabled { get; set; } = true;
        public bool Collides { get; set; }
        public bool UseTimeScale { get; set; }
        /* Glowing particles keep their colour instead of being lit by the sun, e.g. fireflies at night. */
        public bool Emissive { get; set; }

        public int ParticleCount
        {
            get
            {
                lock (_lock)
                {
                    return _particles.Count;
                }
            }
        }

        public void Dispose()
        {
            if (Disposed) return;
            Disposed = true;

            void DoDispose()
            {
                _vao.Dispose();
                _particleVbo.Dispose();
                DrawManager.ParticleRenderer.Remove(this);
                BackgroundUpdater.Remove(this);
            }

            ;
            Executer.ExecuteOnMainThread(DoDispose);
        }

        public void Draw()
        {
            if (!HasMultipleOutputs && (Position - LocalPlayer.Instance.Position).LengthSquared() >
                GeneralSettings.DrawDistanceSquared) return;
            if (ParticleCount > 0)
            {
                Renderer.Enable(EnableCap.Blend);
                Renderer.Enable(EnableCap.DepthTest);
                Shader.Bind();
                Shader["PlayerPosition"] = GameManager.Player.Position;
                Shader["Emissive"] = Emissive ? 1f : 0f;

                _vao.Bind();

                ParticleCreator.IndicesVBO.Bind();
                Renderer.DrawElementsInstanced(PrimitiveType.Triangles, ParticleCreator.IndicesVBO.Count,
                    DrawElementsType.UnsignedShort, IntPtr.Zero, _particlesInMemory);
                ParticleCreator.IndicesVBO.Unbind();

                _vao.Unbind();

                Shader.Unbind();
                Renderer.Disable(EnableCap.Blend);
            }
        }

        public int UpdatesPerSecond => 60;


        public void Update(float DeltaTime)
        {
            if (!HasMultipleOutputs && (Position - LocalPlayer.Instance.Position).LengthSquared() >
                GeneralSettings.DrawDistanceSquared) return;

            lock (_lock)
            {
                var count = _particles.Count;
                var remaining = 0;
                for (var i = 0; i < count; i++)
                {
                    var randomRotation = RandomRotation
                        ? Mathf.RandomVector3(Utils.Rng) * 150 * Time.DeltaTime
                        : Vector3.Zero;
                    var particle = _particles[i];
                    if (!particle.Update(DeltaTime, randomRotation))
                    {
                        // Match the forward-removal loop: its successor waits
                        // until the next tick. Avoid shifting the rest of the list.
                        if (++i < count) _particles[remaining++] = _particles[i];
                        continue;
                    }
                    if (remaining != i) _particles[remaining] = particle;
                    remaining++;
                }
                if (remaining != count) _particles.RemoveRange(remaining, count - remaining);

                BuildBufferAndSendToGPU();
            }
        }

        public void Emit()
        {
            if ((Position - LocalPlayer.Instance.Position).LengthSquared() >
                GeneralSettings.DrawDistanceSquared) return;

            if (ParticleCount == MaxParticles || !Enabled || Time.Paused && UseTimeScale) return;

            var localPositionX = PositionErrorMargin.X * Utils.Rng.NextFloat() * 2f - PositionErrorMargin.X;
            var localPositionY = PositionErrorMargin.Y * Utils.Rng.NextFloat() * 2f - PositionErrorMargin.Y;
            var localPositionZ = PositionErrorMargin.Z * Utils.Rng.NextFloat() * 2f - PositionErrorMargin.Z;
            var particlePosition = new Vector3(localPositionX, localPositionY, localPositionZ);

            var scaleMargin = Utils.Rng.NextFloat();
            var localScaleX = ScaleErrorMargin.X * scaleMargin * 2f - ScaleErrorMargin.X;
            var localScaleY = ScaleErrorMargin.Y * scaleMargin * 2f - ScaleErrorMargin.Y;
            var localScaleZ = ScaleErrorMargin.Z * scaleMargin * 2f - ScaleErrorMargin.Z;

            var particleScale = new Vector3(localScaleX, localScaleY, localScaleZ);
            Vector4 newColor;
            if (Grayscale)
            {
                var shade = Color.Xyz().Average() + Utils.Rng.NextFloat() * .2f - .1f;
                newColor = new Vector4(shade, shade, shade, Color.W);
            }
            else
            {
                if (VariateUniformly)
                {
                    var shade = Utils.Rng.NextFloat() * .2f - .1f;
                    newColor = new Vector4(Color.X + shade, Color.Y + shade, Color.Z + shade, Color.W);
                }
                else
                {
                    newColor = Utils.VariateColor(Color, 50);
                }
            }

            if (Shape == ParticleShape.Cone)
            {
                lock (_lock)
                {
                    _particles.Add(new Particle3D(Position,
                        ParticleCreator.UnitWithinCone(Direction, ConeAngle) * 25 * ConeSpeed,
                        Mathf.RandomVector3(Utils.Rng) * 360,
                        newColor,
                        Scale + particleScale, GravityEffect, ParticleLifetime, Collides));
                }
            }
            else if (Shape == ParticleShape.Sphere)
            {
                if (particlePosition.X * particlePosition.X + particlePosition.Y * particlePosition.Y +
                    particlePosition.Z * particlePosition.Z <=
                    (PositionErrorMargin.X * PositionErrorMargin.X + PositionErrorMargin.Y * PositionErrorMargin.Y +
                     PositionErrorMargin.Z * PositionErrorMargin.Z) / 4.0)
                    lock (_lock)
                    {
                        _particles.Add(new Particle3D(Position + particlePosition, Direction * 25,
                            Mathf.RandomVector3(Utils.Rng) * 360,
                            newColor,
                            Scale + particleScale, GravityEffect, ParticleLifetime, Collides));
                    }
            }
            else
            {
                lock (_lock)
                {
                    _particles.Add(new Particle3D(Position + particlePosition, Direction * 25,
                        Mathf.RandomVector3(Utils.Rng) * 360,
                        newColor,
                        Scale + particleScale, GravityEffect, ParticleLifetime, Collides));
                }
            }
        }

        private void BuildBufferAndSendToGPU()
        {
            if (_particles.Count <= 0)
            {
                // Forget the last upload once everything died; otherwise the first Emit
                // afterwards draws the previous N dead instances until the next upload.
                if (_particlesInMemory != 0) Executer.ExecuteOnMainThread(() => _particlesInMemory = 0);
                return;
            }
            var count = _particles.Count;
            var vec4S = ArrayPool<Vector4>.Shared.Rent(checked(count * 5));
            var queued = false;
            try
            {
                for (var i = count - 1; i > -1; i--)
                {
                    var transMatrix = ConstructTransformationMatrix(_particles[i].Position, _particles[i].Rotation,
                        _particles[i].Scale);
                    vec4S[i * 5 + 0] = _particles[i].Color;
                    vec4S[i * 5 + 1] = transMatrix.Column0();
                    vec4S[i * 5 + 2] = transMatrix.Column1();
                    vec4S[i * 5 + 3] = transMatrix.Column2();
                    vec4S[i * 5 + 4] = transMatrix.Column3();
                }

                Executer.ExecuteOnMainThread(() =>
                {
                    // Executer may replay completed calls after a later call fails.
                    // A failed upload still owns its data for the next retry.
                    if (vec4S == null) return;
                    UpdateVbo(vec4S, count);
                    var completed = vec4S;
                    vec4S = null;
                    ArrayPool<Vector4>.Shared.Return(completed);
                });
                queued = true;
            }
            finally
            {
                if (!queued && vec4S != null) ArrayPool<Vector4>.Shared.Return(vec4S);
            }
        }

        private void BuildBuffers()
        {
            _particleVbo = new VBO<Vector4>(new Vector4[0], 0, VertexAttribPointerType.Float, BufferTarget.ArrayBuffer,
                BufferUsageHint.DynamicDraw);
            _vao = new ParticleVAO(ParticleCreator.VerticesVBO, ParticleCreator.NormalsVBO, _particleVbo);
        }

        private void UpdateVbo(Vector4[] Vec4S, int Count)
        {
            if (Disposed) return;
            _particleVbo.Update(Vec4S, checked(Count * 5), checked(Count * Particle3D.SizeInBytes));
            _particlesInMemory = Count;
        }

        private static Matrix4x4 ConstructTransformationMatrix(Vector3 Position, Vector3 Rotation, Vector3 Scale)
        {
            // Rotation.Y is the angle; a zero angle is no rotation (and dividing by it is NaN).
            var rotationMatrix = Rotation.Y == 0
                ? Matrix4x4.Identity
                : Matrix4x4.CreateFromAxisAngle((Rotation / Rotation.Y).NormalizedFast(), Rotation.Y);
            var transMatrix = Matrix4x4.CreateScale(Scale) * rotationMatrix * Matrix4x4.CreateTranslation(Position);
            return transMatrix;
        }
    }
}
