using System;
using System.Linq;
using System.Numerics;
using Hedra.Engine.IO;
using Hedra.Engine.Rendering.Core;

namespace Hedra.Engine.Rendering.Shaders
{
    public class UniformArray
    {
        private readonly MappingType _mappingType;
        public UniformArray(Type Type, int ShaderId, string Key, int Size, MappingType MappingType)
        {
            this.Key = Key;
            _mappingType = MappingType;
            Mappings = new UniformMapping[Size];
            Log.WriteLine($"Parsing uniform array '{Key}'", LogType.System);
            for (var i = 0; i < Size; i++)
            {
                Log.WriteLine($"Retrieving uniform array element '{Key}[{i}]' from ShaderId '{ShaderId}'",
                    LogType.System);
                var location = Renderer.GetUniformLocation(ShaderId, $"{Key}[{i}]");
                Mappings[i] = new UniformMapping(location, Activator.CreateInstance(Type), MappingType);
            }
        }

        protected UniformMapping[] Mappings { get; set; }
        public string Key { get; }
        public object[] Values => Mappings.Select(M => M.Value).ToArray();

        public bool TryLoadMatrices(Matrix4x4[] Array, int Length)
        {
            if (_mappingType != MappingType.Matrix4 || Length < 0 || Length > Array.Length || Length > Mappings.Length)
                return false;
            if (Length == 0) return true;
            if (Mappings[0].Location >= 0 && Renderer.TryUniformMatrix4x4Array(Mappings[0].Location, false, Array.AsSpan(0, Length)))
            {
                for (var i = 0; i < Length; i++) Mappings[i].SetMatrixValue(Array[i]);
            }
            else
            {
                // Preserve individual locations for providers without the bulk
                // capability, or an array whose first element is inactive.
                for (var i = 0; i < Length; i++)
                {
                    Mappings[i].SetMatrixValue(Array[i]);
                    Shader.LoadMapping(Mappings[i]);
                }
            }
            return true;
        }

        public void Load<T>(T[] Array, int Length)
        {
            for (var i = 0; i < Length; i++)
            {
                Mappings[i].Value = Array[i];
                Shader.LoadMapping(Mappings[i]);
            }
        }
    }
}
