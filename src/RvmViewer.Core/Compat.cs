using System;
using System.Collections.Generic;

namespace RvmViewer.Core
{
    /// <summary>.NET Framework 4.7.2 에 없는 API 보완.</summary>
    public static class Compat
    {
        public const float PI = (float)Math.PI;
        public const float Tau = (float)(2 * Math.PI);

        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);

        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);

        public static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static TValue GetValueOrDefault<TKey, TValue>(this IDictionary<TKey, TValue> dict, TKey key)
            => dict.TryGetValue(key, out var v) ? v : default(TValue);

        public static float Sqrt(float v) => (float)Math.Sqrt(v);
        public static float Sin(float v) => (float)Math.Sin(v);
        public static float Cos(float v) => (float)Math.Cos(v);
        public static float Tan(float v) => (float)Math.Tan(v);
        public static float Acos(float v) => (float)Math.Acos(v);
        public static float Ceiling(float v) => (float)Math.Ceiling(v);
    }
}
