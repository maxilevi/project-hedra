using System;

namespace Hedra.Core
{
    /// <summary>
    /// Serializes access to a shared <see cref="Random"/>. System.Random is not thread-safe: concurrent calls can
    /// corrupt its state so it returns 0 forever. Generation and mesh workers share <see cref="Utils.Rng"/>.
    /// </summary>
    public sealed class SynchronizedRandom : Random
    {
        private readonly object _lock = new object();

        public SynchronizedRandom(Random Inner)
        {
            this.Inner = Inner ?? throw new ArgumentNullException(nameof(Inner));
        }

        public Random Inner { get; }

        public override int Next()
        {
            lock (_lock) return Inner.Next();
        }

        public override int Next(int MaxValue)
        {
            lock (_lock) return Inner.Next(MaxValue);
        }

        public override int Next(int MinValue, int MaxValue)
        {
            lock (_lock) return Inner.Next(MinValue, MaxValue);
        }

        public override double NextDouble()
        {
            lock (_lock) return Inner.NextDouble();
        }

        public override float NextSingle()
        {
            lock (_lock) return Inner.NextSingle();
        }

        public override long NextInt64()
        {
            lock (_lock) return Inner.NextInt64();
        }

        public override long NextInt64(long MaxValue)
        {
            lock (_lock) return Inner.NextInt64(MaxValue);
        }

        public override long NextInt64(long MinValue, long MaxValue)
        {
            lock (_lock) return Inner.NextInt64(MinValue, MaxValue);
        }

        public override void NextBytes(byte[] Buffer)
        {
            lock (_lock) Inner.NextBytes(Buffer);
        }

        public override void NextBytes(Span<byte> Buffer)
        {
            lock (_lock) Inner.NextBytes(Buffer);
        }

        protected override double Sample()
        {
            lock (_lock) return Inner.NextDouble();
        }
    }
}
