using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityEngine
{
    public struct Vector2 : IEquatable<Vector2>
    {
        public float x;
        public float y;

        public const float kEpsilon = 0.00001f;
        public const float kEpsilonNormalSqrt = 1e-15f;

        public Vector2(float x, float y)
        {
            this.x = x;
            this.y = y;
        }

        public static Vector2 zero { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new Vector2(0f, 0f); }
        public static Vector2 one { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new Vector2(1f, 1f); }
        public static Vector2 up { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new Vector2(0f, 1f); }
        public static Vector2 down { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new Vector2(0f, -1f); }
        public static Vector2 left { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new Vector2(-1f, 0f); }
        public static Vector2 right { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => new Vector2(1f, 0f); }

        public float sqrMagnitude
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => x * x + y * y;
        }

        public float magnitude
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (float)Math.Sqrt((double)(x * x + y * y));
        }

        public Vector2 normalized
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                Vector2 v = new Vector2(x, y);
                v.Normalize();
                return v;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Normalize()
        {
            float mag = magnitude;
            if (mag > kEpsilon)
            {
                x /= mag;
                y /= mag;
            }
            else
            {
                x = 0f;
                y = 0f;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dot(Vector2 lhs, Vector2 rhs) => lhs.x * rhs.x + lhs.y * rhs.y;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Distance(Vector2 a, Vector2 b)
        {
            float dx = a.x - b.x;
            float dy = a.y - b.y;
            return (float)Math.Sqrt((double)(dx * dx + dy * dy));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 Lerp(Vector2 a, Vector2 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Vector2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 LerpUnclamped(Vector2 a, Vector2 b, float t)
        {
            return new Vector2(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t);
        }

        public static Vector2 ClampMagnitude(Vector2 vector, float maxLength)
        {
            float sqr = vector.sqrMagnitude;
            if (sqr > maxLength * maxLength)
            {
                float mag = (float)Math.Sqrt(sqr);
                if (mag > kEpsilon)
                {
                    return new Vector2(vector.x / mag * maxLength, vector.y / mag * maxLength);
                }
                return zero;
            }
            return vector;
        }

        public static Vector2 MoveTowards(Vector2 current, Vector2 target, float maxDistanceDelta)
        {
            float dx = target.x - current.x;
            float dy = target.y - current.y;
            float sqr = dx * dx + dy * dy;
            if (sqr == 0f || (maxDistanceDelta >= 0f && sqr <= maxDistanceDelta * maxDistanceDelta))
                return target;
            float dist = (float)Math.Sqrt(sqr);
            return new Vector2(current.x + dx / dist * maxDistanceDelta, current.y + dy / dist * maxDistanceDelta);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 operator -(Vector2 a) => new Vector2(-a.x, -a.y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 operator *(Vector2 a, float d) => new Vector2(a.x * d, a.y * d);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 operator *(float d, Vector2 a) => new Vector2(a.x * d, a.y * d);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector2 operator /(Vector2 a, float d) => new Vector2(a.x / d, a.y / d);

        public static bool operator ==(Vector2 lhs, Vector2 rhs)
        {
            float dx = lhs.x - rhs.x;
            float dy = lhs.y - rhs.y;
            return dx * dx + dy * dy < 9.99999944E-11f;
        }

        public static bool operator !=(Vector2 lhs, Vector2 rhs) => !(lhs == rhs);

        public bool Equals(Vector2 other) => x == other.x && y == other.y;
        public override bool Equals(object obj) => obj is Vector2 other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(x, y);
        public override string ToString()
        {
            CultureInfo inv = CultureInfo.InvariantCulture;
            return $"({x.ToString("0.00", inv)}, {y.ToString("0.00", inv)})";
        }
    }

    public struct Rect
    {
        public float x;
        public float y;
        public float width;
        public float height;

        public Rect(float x, float y, float width, float height)
        {
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
        }

        public float xMin { get => x; set { float oldMax = xMax; x = value; width = oldMax - x; } }
        public float yMin { get => y; set { float oldMax = yMax; y = value; height = oldMax - y; } }
        public float xMax { get => x + width; set => width = value - x; }
        public float yMax { get => y + height; set => height = value - y; }
        public Vector2 center => new Vector2(x + width * 0.5f, y + height * 0.5f);

        public bool Contains(Vector2 point)
        {
            return point.x >= xMin && point.x < xMax && point.y >= yMin && point.y < yMax;
        }

        public static Rect MinMaxRect(float xmin, float ymin, float xmax, float ymax)
        {
            return new Rect(xmin, ymin, xmax - xmin, ymax - ymin);
        }
    }

    public static class Mathf
    {
        public const float PI = (float)Math.PI;
        public const float Infinity = float.PositiveInfinity;
        public const float NegativeInfinity = float.NegativeInfinity;
        public const float Deg2Rad = PI / 180f;
        public const float Rad2Deg = 180f / PI;
        public static readonly float Epsilon = float.Epsilon;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Abs(float f) => Math.Abs(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Abs(int value) => Math.Abs(value);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Min(float a, float b) => a < b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Min(int a, int b) => a < b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Max(float a, float b) => a > b ? a : b;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Max(int a, int b) => a > b ? a : b;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Clamp(float value, float min, float max) => value < min ? min : (value > max ? max : value);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Clamp(int value, int min, int max) => value < min ? min : (value > max ? max : value);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sqrt(float f) => (float)Math.Sqrt(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sin(float f) => (float)Math.Sin(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Cos(float f) => (float)Math.Cos(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Acos(float f) => (float)Math.Acos(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Asin(float f) => (float)Math.Asin(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Exp(float power) => (float)Math.Exp(power);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Pow(float f, float p) => (float)Math.Pow(f, p);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Log(float f) => (float)Math.Log(f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Floor(float f) => (float)Math.Floor(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Ceil(float f) => (float)Math.Ceiling(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Round(float f) => (float)Math.Round(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int RoundToInt(float f) => (int)Math.Round(f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Sign(float f) => f >= 0f ? 1f : -1f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float InverseLerp(float a, float b, float value) => a != b ? Clamp01((value - a) / (b - a)) : 0f;

        public static float SmoothStep(float from, float to, float t)
        {
            t = Clamp01(t);
            t = -2f * t * t * t + 3f * t * t;
            return to * t + from * (1f - t);
        }

        public static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Abs(target - current) <= maxDelta) return target;
            return current + Sign(target - current) * maxDelta;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Repeat(float t, float length)
        {
            return Clamp(t - Floor(t / length) * length, 0f, length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float DeltaAngle(float current, float target)
        {
            float delta = Repeat(target - current, 360f);
            if (delta > 180f) delta -= 360f;
            return delta;
        }

        public static float MoveTowardsAngle(float current, float target, float maxDelta)
        {
            float deltaAngle = DeltaAngle(current, target);
            if (-maxDelta < deltaAngle && deltaAngle < maxDelta) return target;
            target = current + deltaAngle;
            return MoveTowards(current, target, maxDelta);
        }

        public static bool Approximately(float a, float b)
        {
            return Abs(b - a) < Max(1E-06f * Max(Abs(a), Abs(b)), Epsilon * 8f);
        }
    }

    public sealed class TextAsset
    {
        public string text { get; set; } = string.Empty;
    }

    public static class Resources
    {
        public static T Load<T>(string path) where T : class
        {
            if (typeof(T) == typeof(TextAsset) && string.Equals(path, "Maps/sylvan_meridian_v2", StringComparison.OrdinalIgnoreCase))
            {
                string found = FindResourceJson(path + ".json");
                if (found != null)
                {
                    return new TextAsset { text = File.ReadAllText(found) } as T;
                }
            }
            return null;
        }

        public static string FindResourceJson(string relPath)
        {
            string[] roots =
            {
                Directory.GetCurrentDirectory(),
                AppContext.BaseDirectory,
            };
            for (int r = 0; r < roots.Length; r++)
            {
                string dir = roots[r];
                for (int up = 0; up < 8 && !string.IsNullOrEmpty(dir); up++)
                {
                    string cand1 = Path.Combine(dir, "prototype", "Assets", "LaneSlice", "Resources", relPath);
                    if (File.Exists(cand1)) return cand1;
                    string cand2 = Path.Combine(dir, "Assets", "LaneSlice", "Resources", relPath);
                    if (File.Exists(cand2)) return cand2;
                    dir = Path.GetDirectoryName(dir);
                }
            }
            return null;
        }
    }

    public static class JsonUtility
    {
        private static readonly JsonSerializerOptions ReadOpts = new JsonSerializerOptions
        {
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        private static readonly JsonSerializerOptions WriteOptsPretty = new JsonSerializerOptions
        {
            IncludeFields = true,
            WriteIndented = true,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        private static readonly JsonSerializerOptions WriteOptsCompact = new JsonSerializerOptions
        {
            IncludeFields = true,
            WriteIndented = false,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        public static T FromJson<T>(string json)
        {
            if (string.IsNullOrEmpty(json)) return default;
            return JsonSerializer.Deserialize<T>(json, ReadOpts);
        }

        public static string ToJson(object obj, bool prettyPrint = false)
        {
            if (obj == null) return "{}";
            return JsonSerializer.Serialize(obj, obj.GetType(), prettyPrint ? WriteOptsPretty : WriteOptsCompact);
        }
    }

    public enum KeyCode
    {
        None = 0,
        Backspace = 8, Tab = 9, Clear = 12, Return = 13, Pause = 19, Escape = 27, Space = 32,
        Alpha0 = 48, Alpha1 = 49, Alpha2 = 50, Alpha3 = 51, Alpha4 = 52,
        Alpha5 = 53, Alpha6 = 54, Alpha7 = 55, Alpha8 = 56, Alpha9 = 57,
        A = 97, B = 98, C = 99, D = 100, E = 101, F = 102, G = 103, H = 104, I = 105, J = 106,
        K = 107, L = 108, M = 109, N = 110, O = 111, P = 112, Q = 113, R = 114, S = 115, T = 116,
        U = 117, V = 118, W = 119, X = 120, Y = 121, Z = 122,
        F1 = 282, F2 = 283, F3 = 284, F4 = 285, F5 = 286, F6 = 287, F7 = 288, F8 = 289, F9 = 290, F10 = 291,
        RightShift = 303, LeftShift = 304, RightControl = 305, LeftControl = 306, RightAlt = 307, LeftAlt = 308,
        Mouse0 = 323, Mouse1 = 324, Mouse2 = 325, Mouse3 = 326, Mouse4 = 327, Mouse5 = 328, Mouse6 = 329,
    }

    public static class Application
    {
        public static string persistentDataPath => Path.GetTempPath();
    }

    public static class Debug
    {
        public static void Log(object message) => Console.WriteLine(message?.ToString() ?? string.Empty);
        public static void LogWarning(object message) => Console.WriteLine("[WARN] " + (message?.ToString() ?? string.Empty));
        public static void LogError(object message) => Console.Error.WriteLine("[ERR] " + (message?.ToString() ?? string.Empty));
    }
}
