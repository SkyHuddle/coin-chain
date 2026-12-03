namespace CoinChain.Core
{
    /// <summary>
    /// xorshift64* operating on a ulong held by the caller (the game state owns its stream).
    /// Static helpers keep the state a plain value so cloning a GameState clones the stream.
    /// </summary>
    public static class Rng
    {
        /// <summary>splitmix64: turns any seed (including 0) into a good non-zero xorshift state.</summary>
        public static ulong Seed(ulong seed)
        {
            ulong z = seed + 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return z == 0 ? 0x2545F4914F6CDD1DUL : z;
        }

        public static ulong Next(ref ulong s)
        {
            ulong x = s;
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            s = x;
            return x * 0x2545F4914F6CDD1DUL;
        }

        /// <summary>Uniform-ish int in [0, n). Multiply-shift on the top 32 bits; bias is below 1e-9 for our n.</summary>
        public static int NextInt(ref ulong s, int n)
        {
            ulong r = Next(ref s) >> 32;
            return (int)((r * (ulong)n) >> 32);
        }

        public static double NextDouble(ref ulong s)
        {
            return (Next(ref s) >> 11) * (1.0 / 9007199254740992.0);
        }

        /// <summary>Cheap 64-bit mixer for deterministic hashing (not a stream).</summary>
        public static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 33)) * 0xFF51AFD7ED558CCDUL;
            z = (z ^ (z >> 33)) * 0xC4CEB9FE1A85EC53UL;
            return z ^ (z >> 33);
        }
    }
}
