// Headless .NET CI compile & math/data surface for TacSim Unity 6 scripts (`unity/CI~/TacSim.CI.csproj`).
// Unity's AssetDatabase ignores `*~` directories, so this file is never imported inside the Unity Editor.
using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEngine
{
    public class MissingReferenceException : SystemException { public MissingReferenceException(string message) : base(message) { } }
    public sealed class SerializeField : Attribute { }
    public sealed class HeaderAttribute : Attribute { public HeaderAttribute(string _) { } }
    public sealed class TooltipAttribute : Attribute { public TooltipAttribute(string _) { } }
    public sealed class RangeAttribute : Attribute { public RangeAttribute(float min, float max) { } }
    public sealed class RequireComponent : Attribute
    {
        public RequireComponent(Type a) { }
        public RequireComponent(Type a, Type b) { }
        public RequireComponent(Type a, Type b, Type c) { }
    }
    public sealed class CreateAssetMenuAttribute : Attribute
    {
        public string fileName;
        public string menuName;
        public int order;
    }
    public sealed class DisallowMultipleComponent : Attribute { }
    public sealed class ExecuteAlways : Attribute { }
    public sealed class DefaultExecutionOrder : Attribute
    {
        public int order { get; }
        public DefaultExecutionOrder(int order) => this.order = order;
    }
    public sealed class HideInInspector : Attribute { }
    public enum RuntimeInitializeLoadType { AfterSceneLoad, BeforeSceneLoad, SubsystemRegistration }
    public sealed class RuntimeInitializeOnLoadMethodAttribute : Attribute
    {
        public RuntimeInitializeOnLoadMethodAttribute() { }
        public RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType _) { }
    }

    public static class Mathf
    {
        public const float PI = (float)Math.PI;
        public const float Deg2Rad = PI / 180f;
        public const float Rad2Deg = 180f / PI;
        public const float Epsilon = 1.192092896e-07F;
        public const float Infinity = float.PositiveInfinity;

        public static float Abs(float f) => Math.Abs(f);
        public static int Abs(int v) => Math.Abs(v);
        public static float Min(float a, float b) => a < b ? a : b;
        public static int Min(int a, int b) => a < b ? a : b;
        public static float Max(float a, float b) => a > b ? a : b;
        public static int Max(int a, int b) => a > b ? a : b;
        public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static float Clamp01(float v) => Clamp(v, 0f, 1f);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
        public static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
        public static float InverseLerp(float a, float b, float v) => Math.Abs(b - a) > 1e-6f ? Clamp01((v - a) / (b - a)) : 0f;
        public static float Sin(float f) => (float)Math.Sin(f);
        public static float Cos(float f) => (float)Math.Cos(f);
        public static float Tan(float f) => (float)Math.Tan(f);
        public static float Asin(float f) => (float)Math.Asin(f);
        public static float Acos(float f) => (float)Math.Acos(f);
        public static float Atan2(float y, float x) => (float)Math.Atan2(y, x);
        public static float Sqrt(float f) => (float)Math.Sqrt(f);
        public static float Pow(float f, float p) => (float)Math.Pow(f, p);
        public static float Log(float f) => (float)Math.Log(f);
        public static float Exp(float p) => (float)Math.Exp(p);
        public static float Floor(float f) => (float)Math.Floor(f);
        public static float Ceil(float f) => (float)Math.Ceiling(f);
        public static float Round(float f) => (float)Math.Round(f);
        public static int FloorToInt(float f) => (int)Math.Floor(f);
        public static int CeilToInt(float f) => (int)Math.Ceiling(f);
        public static int RoundToInt(float f) => (int)Math.Round(f);
        public static float Sign(float f) => f >= 0f ? 1f : -1f;
        public static float Repeat(float t, float length) => Clamp(t - Floor(t / length) * length, 0f, length);
        public static float PingPong(float t, float length) { t = Repeat(t, length * 2f); return length - Abs(t - length); }
        public static float DeltaAngle(float current, float target)
        {
            float num = Repeat(target - current, 360f);
            if (num > 180f) num -= 360f;
            return num;
        }
        public static float LerpAngle(float a, float b, float t) => a + DeltaAngle(a, b) * Clamp01(t);
        public static float MoveTowards(float current, float target, float maxDelta) =>
            Abs(target - current) <= maxDelta ? target : current + Sign(target - current) * maxDelta;
        public static float MoveTowardsAngle(float current, float target, float maxDelta)
        {
            float d = DeltaAngle(current, target);
            if (-maxDelta < d && d < maxDelta) return target;
            return MoveTowards(current, current + d, maxDelta);
        }
        public static float SmoothStep(float from, float to, float t)
        {
            t = Clamp01(t);
            t = -2f * t * t * t + 3f * t * t;
            return to * t + from * (1f - t);
        }
        public static bool Approximately(float a, float b) => Abs(b - a) < Max(1e-6f * Max(Abs(a), Abs(b)), Epsilon * 8f);
        public static float PerlinNoise(float x, float y) => 0.5f + 0.5f * Sin(x * 1.7f + Cos(y * 2.3f));
    }

    public struct Vector2 : IEquatable<Vector2>
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => new Vector2(0f, 0f);
        public static Vector2 one => new Vector2(1f, 1f);
        public static Vector2 up => new Vector2(0f, 1f);
        public static Vector2 down => new Vector2(0f, -1f);
        public static Vector2 left => new Vector2(-1f, 0f);
        public static Vector2 right => new Vector2(1f, 0f);
        public float magnitude => Mathf.Sqrt(x * x + y * y);
        public float sqrMagnitude => x * x + y * y;
        public Vector2 normalized { get { float m = magnitude; return m > 1e-5f ? this / m : zero; } }
        public void Normalize() { this = normalized; }
        public static float Distance(Vector2 a, Vector2 b) => (a - b).magnitude;
        public static float Dot(Vector2 a, Vector2 b) => a.x * b.x + a.y * b.y;
        public static Vector2 Lerp(Vector2 a, Vector2 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static Vector2 operator +(Vector2 a, Vector2 b) => new Vector2(a.x + b.x, a.y + b.y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new Vector2(a.x - b.x, a.y - b.y);
        public static Vector2 operator -(Vector2 a) => new Vector2(-a.x, -a.y);
        public static Vector2 operator *(Vector2 a, float d) => new Vector2(a.x * d, a.y * d);
        public static Vector2 operator *(float d, Vector2 a) => new Vector2(a.x * d, a.y * d);
        public static Vector2 operator /(Vector2 a, float d) => new Vector2(a.x / d, a.y / d);
        public static bool operator ==(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 9.99999944e-11f;
        public static bool operator !=(Vector2 a, Vector2 b) => !(a == b);
        public bool Equals(Vector2 other) => x == other.x && y == other.y;
        public override bool Equals(object obj) => obj is Vector2 o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(x, y);
    }

    public struct Vector3 : IEquatable<Vector3>
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public Vector3(float x, float y) { this.x = x; this.y = y; this.z = 0f; }
        public static Vector3 zero => new Vector3(0f, 0f, 0f);
        public static Vector3 one => new Vector3(1f, 1f, 1f);
        public static Vector3 up => new Vector3(0f, 1f, 0f);
        public static Vector3 down => new Vector3(0f, -1f, 0f);
        public static Vector3 left => new Vector3(-1f, 0f, 0f);
        public static Vector3 right => new Vector3(1f, 0f, 0f);
        public static Vector3 forward => new Vector3(0f, 0f, 1f);
        public static Vector3 back => new Vector3(0f, 0f, -1f);
        public float magnitude => Mathf.Sqrt(x * x + y * y + z * z);
        public float sqrMagnitude => x * x + y * y + z * z;
        public Vector3 normalized { get { float m = magnitude; return m > 1e-5f ? this / m : zero; } }
        public static float Distance(Vector3 a, Vector3 b) => (a - b).magnitude;
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static float Angle(Vector3 from, Vector3 to)
        {
            float denom = MathF.Sqrt(from.sqrMagnitude * to.sqrMagnitude);
            if (denom < 1e-15f) return 0f;
            float dot = Mathf.Clamp(Dot(from, to) / denom, -1f, 1f);
            return MathF.Acos(dot) * Mathf.Rad2Deg;
        }
        public static Vector3 Cross(Vector3 a, Vector3 b) =>
            new Vector3(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float SignedAngle(Vector3 from, Vector3 to, Vector3 axis) => 0f;
        public static Vector3 ProjectOnPlane(Vector3 vector, Vector3 planeNormal)
        {
            float sqrMag = Dot(planeNormal, planeNormal);
            return sqrMag < Mathf.Epsilon ? vector : vector - planeNormal * (Dot(vector, planeNormal) / sqrMag);
        }
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * Mathf.Clamp01(t);
        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDistanceDelta)
        {
            Vector3 toVec = target - current;
            float sqDist = toVec.sqrMagnitude;
            if (sqDist == 0f || (maxDistanceDelta >= 0f && sqDist <= maxDistanceDelta * maxDistanceDelta))
                return target;
            float dist = Mathf.Sqrt(sqDist);
            return current + toVec / dist * maxDistanceDelta;
        }
        public static Vector3 Min(Vector3 a, Vector3 b) => new Vector3(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Min(a.z, b.z));
        public static Vector3 Max(Vector3 a, Vector3 b) => new Vector3(Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y), Mathf.Max(a.z, b.z));
        public static Vector3 Scale(Vector3 a, Vector3 b) => new Vector3(a.x * b.x, a.y * b.y, a.z * b.z);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator -(Vector3 a) => new Vector3(-a.x, -a.y, -a.z);
        public static Vector3 operator *(Vector3 a, float d) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator *(float d, Vector3 a) => new Vector3(a.x * d, a.y * d, a.z * d);
        public static Vector3 operator /(Vector3 a, float d) => new Vector3(a.x / d, a.y / d, a.z / d);
        public static bool operator ==(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 1e-10f;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public bool Equals(Vector3 other) => this == other;
        public override bool Equals(object obj) => obj is Vector3 o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(x, y, z);
        public override string ToString() => $"({x:0.###}, {y:0.###}, {z:0.###})";
    }

    public struct Vector4
    {
        public float x, y, z, w;
        public static Vector4 zero => new Vector4(0f, 0f, 0f, 0f);
        public Vector4(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Vector4 one => new Vector4(1f, 1f, 1f, 1f);
        public static Vector4 operator +(Vector4 a, Vector4 b) => new Vector4(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w);
        public static Vector4 operator *(Vector4 a, float d) => new Vector4(a.x * d, a.y * d, a.z * d, a.w * d);
        public static implicit operator Vector4(Color c) => new Vector4(c.r, c.g, c.b, c.a);
        public static bool operator ==(Vector4 a, Vector4 b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;
        public static bool operator !=(Vector4 a, Vector4 b) => !(a == b);
        public override bool Equals(object obj) => obj is Vector4 o && this == o;
        public override int GetHashCode() => HashCode.Combine(x, y, z, w);
    }

    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => new Quaternion(0f, 0f, 0f, 1f);
        public Vector3 eulerAngles { get => Vector3.zero; set { } }
        public static Quaternion Euler(float x, float y, float z)
        {
            float cx = MathF.Cos(x * 0.5f * Mathf.Deg2Rad), sx = MathF.Sin(x * 0.5f * Mathf.Deg2Rad);
            float cy = MathF.Cos(y * 0.5f * Mathf.Deg2Rad), sy = MathF.Sin(y * 0.5f * Mathf.Deg2Rad);
            float cz = MathF.Cos(z * 0.5f * Mathf.Deg2Rad), sz = MathF.Sin(z * 0.5f * Mathf.Deg2Rad);
            return new Quaternion(
                sx * cy * cz + cx * sy * sz,
                cx * sy * cz - sx * cy * sz,
                cx * cy * sz - sx * sy * cz,
                cx * cy * cz + sx * sy * sz);
        }
        public static Quaternion Euler(Vector3 euler) => Euler(euler.x, euler.y, euler.z);
        public static float Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
        public static float Angle(Quaternion a, Quaternion b)
        {
            float dot = MathF.Min(MathF.Abs(Dot(a, b)), 1f);
            return dot > 0.999999f ? 0f : MathF.Acos(dot) * 2f * Mathf.Rad2Deg;
        }
        public static Quaternion LookRotation(Vector3 forward) => identity;
        public static Quaternion LookRotation(Vector3 forward, Vector3 upwards) => identity;
        public static Quaternion FromToRotation(Vector3 fromDirection, Vector3 toDirection) => identity;
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => b;
        public static Quaternion Lerp(Quaternion a, Quaternion b, float t) => b;
        public static Quaternion AngleAxis(float angle, Vector3 axis) => identity;
        public static Quaternion Inverse(Quaternion rotation) => identity;
        public static Quaternion operator *(Quaternion lhs, Quaternion rhs) => identity;
        public static Vector3 operator *(Quaternion rotation, Vector3 point) => point;
    }

    public struct Color
    {
        public float r, g, b, a;
        public Color(float r, float g, float b, float a = 1f) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static Color white => new Color(1f, 1f, 1f, 1f);
        public static Color black => new Color(0f, 0f, 0f, 1f);
        public static Color clear => new Color(0f, 0f, 0f, 0f);
        public static Color gray => new Color(0.5f, 0.5f, 0.5f, 1f);
        public static Color grey => gray;
        public static Color red => new Color(1f, 0f, 0f, 1f);
        public static Color green => new Color(0f, 1f, 0f, 1f);
        public static Color blue => new Color(0f, 0f, 1f, 1f);
        public static Color cyan => new Color(0f, 1f, 1f, 1f);
        public static Color yellow => new Color(1f, 0.92f, 0.016f, 1f);
        public float maxColorComponent => Mathf.Max(r, Mathf.Max(g, b));
        public static Color HSVToRGB(float H, float S, float V) => new Color(V, V * (1f - S * 0.5f), V * (1f - S), 1f);
        public static Color Lerp(Color a, Color b, float t) =>
            new Color(Mathf.Lerp(a.r, b.r, t), Mathf.Lerp(a.g, b.g, t), Mathf.Lerp(a.b, b.b, t), Mathf.Lerp(a.a, b.a, t));
        public static Color operator *(Color a, float b) => new Color(a.r * b, a.g * b, a.b * b, a.a * b);
        public static Color operator *(float b, Color a) => a * b;
        public static Color operator +(Color a, Color b) => new Color(a.r + b.r, a.g + b.g, a.b + b.b, a.a + b.a);
    }

    public struct Color32
    {
        public byte r, g, b, a;
        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public static implicit operator Color(Color32 c) => new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
        public static implicit operator Color32(Color c) =>
            new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(c.a * 255f), 0, 255));
    }

    public struct Rect
    {
        public float x, y, width, height;
        public Rect(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
        public float xMin { get => x; set { float xmax = xMax; x = value; width = xmax - x; } }
        public float yMin { get => y; set { float ymax = yMax; y = value; height = ymax - y; } }
        public float xMax { get => x + width; set => width = value - x; }
        public float yMax { get => y + height; set => height = value - y; }
        public Vector2 min => new Vector2(xMin, yMin);
        public Vector2 max => new Vector2(xMax, yMax);
        public Vector2 center => new Vector2(x + width * 0.5f, y + height * 0.5f);
        public Vector2 size => new Vector2(width, height);
        public Rect(Vector2 position, Vector2 size) : this(position.x, position.y, size.x, size.y) { }
        public static Rect MinMaxRect(float xmin, float ymin, float xmax, float ymax) => new Rect(xmin, ymin, xmax - xmin, ymax - ymin);
        public bool Overlaps(Rect other) => other.xMax > xMin && other.xMin < xMax && other.yMax > yMin && other.yMin < yMax;
        public bool Contains(Vector2 point) => point.x >= xMin && point.x < xMax && point.y >= yMin && point.y < yMax;
    }

    public struct Bounds
    {
        private Vector3 _center;
        private Vector3 _extents;
        public Bounds(Vector3 center, Vector3 size) { _center = center; _extents = size * 0.5f; }
        public Vector3 center { get => _center; set => _center = value; }
        public Vector3 extents { get => _extents; set => _extents = value; }
        public Vector3 size { get => _extents * 2f; set => _extents = value * 0.5f; }
        public Vector3 min => _center - _extents;
        public Vector3 max => _center + _extents;
        public void Encapsulate(Vector3 point)
        {
            Vector3 mn = Vector3.Min(min, point);
            Vector3 mx = Vector3.Max(max, point);
            _center = (mn + mx) * 0.5f;
            _extents = (mx - mn) * 0.5f;
        }
        public void Encapsulate(Bounds b) { Encapsulate(b.min); Encapsulate(b.max); }
    }

    public struct Ray
    {
        public Vector3 origin;
        public Vector3 direction;
        public Ray(Vector3 o, Vector3 d) { origin = o; direction = d.normalized; }
    }

    public struct RaycastHit
    {
        public Vector3 point;
        public Vector3 normal;
        public float distance;
        public Collider collider;
        public Transform transform => collider?.transform;
    }

    public enum QueryTriggerInteraction { UseGlobal = 0, Ignore = 1, Collide = 2 }

    public static class Physics
    {
        public static bool Raycast(Ray ray, out RaycastHit hitInfo, float maxDistance = float.PositiveInfinity, int layerMask = -1, QueryTriggerInteraction queryTriggerInteraction = QueryTriggerInteraction.UseGlobal)
        {
            hitInfo = default;
            return false;
        }
        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hitInfo, float maxDistance = float.PositiveInfinity, int layerMask = -1, QueryTriggerInteraction queryTriggerInteraction = QueryTriggerInteraction.UseGlobal)
        {
            hitInfo = default;
            return false;
        }
        public static void SyncTransforms() { }
        public static bool SphereCast(Vector3 origin, float radius, Vector3 direction, out RaycastHit hitInfo, float maxDistance = float.PositiveInfinity, int layerMask = -1, QueryTriggerInteraction queryTriggerInteraction = QueryTriggerInteraction.UseGlobal)
        {
            hitInfo = default;
            return false;
        }
        public static Collider[] OverlapSphere(Vector3 position, float radius, int layerMask = -1) => Array.Empty<Collider>();
        public static int OverlapSphereNonAlloc(Vector3 position, float radius, Collider[] results, int layerMask = -1) => 0;
    }

    public static class PlayerPrefs
    {
        public static bool HasKey(string key) => false;
        public static string GetString(string key, string defaultValue = "") => defaultValue;
        public static void SetString(string key, string value) { }
        public static int GetInt(string key, int defaultValue = 0) => defaultValue;
        public static void SetInt(string key, int value) { }
        public static void DeleteKey(string key) { }
        public static void DeleteAll() { }
        public static void Save() { }
    }

    public enum Space { World, Self }
    public enum PrimitiveType { Sphere, Capsule, Cylinder, Cube, Plane, Quad }
    public enum LightType { Spot, Directional, Point, Area }
    public enum LightShadows { None, Hard, Soft }
    public enum CameraClearFlags { Skybox = 1, Color = 2, SolidColor = 2, Depth = 3, Nothing = 4 }
    public enum CursorLockMode { None, Locked, Confined }
    public enum FontStyle { Normal, Bold, Italic, BoldAndItalic }
    public enum TextAnchor { UpperLeft, UpperCenter, UpperRight, MiddleLeft, MiddleCenter, MiddleRight, LowerLeft, LowerCenter, LowerRight }
    public enum HorizontalWrapMode { Wrap, Overflow }
    public enum VerticalWrapMode { Truncate, Overflow }
    public enum AudioRolloffMode { Logarithmic, Linear, Custom }
    public enum CollisionFlags { None = 0, Sides = 1, Above = 2, Below = 4 }
    public enum SendMessageOptions { RequireReceiver, DontRequireReceiver }
    public enum HideFlags { None = 0, HideAndDontSave = 61 }

    public enum KeyCode
    {
        None = 0, Backspace = 8, Tab = 9, Return = 13, Escape = 27, Space = 32,
        Plus = 43, Comma = 44, Minus = 45, Period = 46, Slash = 47,
        Alpha0 = 48, Alpha1 = 49, Alpha2 = 50, Alpha3 = 51, Alpha4 = 52, Alpha5 = 53, Alpha6 = 54, Alpha7 = 55, Alpha8 = 56, Alpha9 = 57,
        Equals = 61, At = 64,
        LeftBracket = 91, RightBracket = 93,
        A = 97, B = 98, C = 99, D = 100, E = 101, F = 102, G = 103, H = 104, I = 105, J = 106, K = 107, L = 108, M = 109,
        N = 110, O = 111, P = 112, Q = 113, R = 114, S = 115, T = 116, U = 117, V = 118, W = 119, X = 120, Y = 121, Z = 122,
        KeypadMinus = 269, KeypadPlus = 270, KeypadEnter = 271, UpArrow = 273, DownArrow = 274, RightArrow = 275, LeftArrow = 276, PageUp = 280, PageDown = 281,
        F1 = 282, F2 = 283, F3 = 284, F4 = 285, F5 = 286, F6 = 287, F7 = 288, F8 = 289, F9 = 290, F10 = 291, F11 = 292, F12 = 293,
        RightShift = 303, LeftShift = 304, RightControl = 305, LeftControl = 306, RightAlt = 307, LeftAlt = 308
    }

    public static class Input
    {
        public static Vector3 mousePosition => Vector3.zero;
        public static Vector2 mouseScrollDelta => Vector2.zero;
        public static string inputString => string.Empty;
        /// <summary>The keys that a test presses in this frame, and those that it holds.</summary>
        public static readonly System.Collections.Generic.HashSet<KeyCode> Pressed = new System.Collections.Generic.HashSet<KeyCode>();
        public static readonly System.Collections.Generic.HashSet<KeyCode> Held = new System.Collections.Generic.HashSet<KeyCode>();
        public static bool anyKey => Held.Count + Pressed.Count > 0;
        public static bool GetKey(KeyCode key) => Held.Contains(key) || Pressed.Contains(key);
        public static bool GetKeyDown(KeyCode key) => Pressed.Contains(key);
        public static bool GetKeyUp(KeyCode key) => false;
        public static bool GetMouseButton(int button) => false;
        public static bool GetMouseButtonDown(int button) => false;
        public static bool GetMouseButtonUp(int button) => false;
        public static float GetAxis(string axisName) => 0f;
        public static float GetAxisRaw(string axisName) => 0f;
    }

    public enum EventType { KeyDown = 4, KeyUp = 5 }

    /// <summary>A key as the fields of the engine read it.</summary>
    public sealed class Event
    {
        /// <summary>The keys that a test presses in this frame, in their order. A key that is no letter has none.</summary>
        public static readonly System.Collections.Generic.Queue<Event> Coming = new System.Collections.Generic.Queue<Event>();
        public EventType rawType { get; set; } = EventType.KeyDown;
        public KeyCode keyCode { get; set; }
        public char character { get; set; }
        public static bool PopEvent(Event outEvent)
        {
            if (Coming.Count == 0) return false;
            var next = Coming.Dequeue();
            (outEvent.rawType, outEvent.keyCode, outEvent.character) = (next.rawType, next.keyCode, next.character);
            return true;
        }
    }

    public static class Cursor
    {
        public static CursorLockMode lockState { get; set; }
        public static bool visible { get; set; } = true;
    }

    public enum FullScreenMode
    {
        ExclusiveFullScreen = 0,
        FullScreenWindow = 1,
        MaximizedWindow = 2,
        Windowed = 3
    }

    public struct Resolution
    {
        public int width { get; set; }
        public int height { get; set; }
    }

    public sealed class Display
    {
        public static Display main { get; } = new Display();
        public int systemWidth { get; set; } = 1920;
        public int systemHeight { get; set; } = 1080;
    }

    public static class Screen
    {
        public static int width { get; private set; } = 1920;
        public static int height { get; private set; } = 1080;
        public static float dpi { get; set; } = 96f;
        public static FullScreenMode fullScreenMode { get; set; } = FullScreenMode.Windowed;
        public static Resolution[] resolutions { get; set; } = new[]
        {
            new Resolution { width = 1920, height = 1080 },
            new Resolution { width = 1600, height = 900 }
        };
        public static void SetResolution(int w, int h, FullScreenMode mode)
        {
            width = w;
            height = h;
            fullScreenMode = mode;
        }
    }

    public static class Time
    {
        public static float time { get; set; }
        public static float unscaledTime { get; set; }
        public static float realtimeSinceStartup { get; set; }
        public static float deltaTime { get; set; } = 0.016f;
        public static float unscaledDeltaTime { get; set; } = 0.016f;
        public static float fixedDeltaTime { get; set; } = 0.02f;
        public static float captureDeltaTime { get; set; }
        public static int frameCount { get; private set; } = 1;
    }

    public static class Application
    {
        public static bool isPlaying => false;
        public static bool isEditor => true;
        public static string dataPath => string.Empty;
        public static string streamingAssetsPath => string.Empty;
        public static string persistentDataPath => string.Empty;
        public static string version => "0.1.0";
        public static int targetFrameRate { get; set; }
        public static bool runInBackground { get; set; }
        public static event Action<string, string, LogType> logMessageReceived { add { } remove { } }
        public static void OpenURL(string url) { }
        public static void Quit() { }
        public static void Quit(int exitCode) { }
    }

    public class WaitForEndOfFrame { }

    public enum LogType { Error, Assert, Warning, Log, Exception }

    public static class Random
    {
        public static void InitState(int seed) { }
    }

    public static class Debug
    {
        public static void Log(object message) { }
        public static void LogWarning(object message) { }
        public static void LogError(object message) { }
        public static void LogException(Exception exception) { }
    }

    public static class QualitySettings
    {
        public static int vSyncCount { get; set; }
        public static Rendering.RenderPipelineAsset renderPipeline { get; set; }
        public static string[] names { get; set; } = new[] { "Low", "Medium", "High", "Ultra" };
        private static int _qualityLevel = 2;
        public static int GetQualityLevel() => _qualityLevel;
        public static void SetQualityLevel(int index, bool applyExpensiveChanges = true) => _qualityLevel = index;
    }

    public static class RenderSettings
    {
        public static Material skybox { get; set; }
        public static Rendering.AmbientMode ambientMode { get; set; }
        public static Color ambientLight { get; set; }
        public static Color ambientSkyColor { get; set; }
        public static Color ambientEquatorColor { get; set; }
        public static Color ambientGroundColor { get; set; }
        public static float ambientIntensity { get; set; }
        public static bool fog { get; set; }
        public static Color fogColor { get; set; }
        public static float fogDensity { get; set; }
    }

    public class Object
    {
        public virtual string name { get; set; } = string.Empty;
        public HideFlags hideFlags { get; set; }
        /// <summary>
        /// Whether what was destroyed equals null and takes no words, as in the engine. The screens of the pictures go by it. Many
        /// older tests build a window twice and hold on to the first, so it is off for them.
        /// </summary>
        public static bool GoneIsNull;
        private bool _isGone;
        protected internal bool IsGone { get => GoneIsNull && _isGone; internal set => _isGone = value; }
        public static bool operator ==(Object one, Object other) => ReferenceEquals(one, other) || (one is null || one.IsGone) && (other is null || other.IsGone);
        public static bool operator !=(Object one, Object other) => !(one == other);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        public static void Destroy(Object obj, float t = 0f)
        {
            if (!Application.isPlaying && obj != null)
                throw new InvalidOperationException("Destroy may not be called from edit mode! Use DestroyImmediate instead.");
        }
        public static void DestroyImmediate(Object obj, bool allowDestroyingAssets = false)
        {
            if (obj is GameObject go)
            {
                var cams = go.GetComponentsInChildren<Camera>(includeInactive: true);
                for (int i = 0; i < cams.Length; i++)
                    Camera.Unregister(cams[i]);
                var parts = go.GetComponentsInChildren<Component>(includeInactive: true);
                foreach (var part in parts)
                    part.OnGone();
                if (go.transform != null)
                    go.transform.SetParent(null);
                foreach (var part in parts)
                    part.IsGone = part.gameObject.IsGone = true;
            }
            else if (obj is Component comp && comp.gameObject != null)
            {
                if (comp is Camera cam)
                    Camera.Unregister(cam);
                comp.gameObject.RemoveComponentInternal(comp);
            }
        }
        public static void DontDestroyOnLoad(Object target) { }
        public static T Instantiate<T>(T original) where T : Object => original;
        public static T Instantiate<T>(T original, Transform parent, bool instantiateInWorldSpace = false) where T : Object => original;
        public static T Instantiate<T>(T original, Vector3 position, Quaternion rotation) where T : Object => original;
        public static T Instantiate<T>(T original, Vector3 position, Quaternion rotation, Transform parent) where T : Object => original;
        private static GameObject CloneHierarchy(GameObject original)
        {
            var go = new GameObject(original?.name ?? "Clone");
            if (original != null)
            {
                go.SetActive(original.activeSelf);
                go.transform.localPosition = original.transform.localPosition;
                go.transform.localRotation = original.transform.localRotation;
                go.transform.localScale = original.transform.localScale;
                if (original.GetComponent<MeshFilter>() != null)
                    go.AddComponent<MeshFilter>();
                var origMr = original.GetComponent<MeshRenderer>();
                if (origMr != null)
                {
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.enabled = origMr.enabled;
                    mr.sharedMaterial = origMr.sharedMaterial;
                    mr.sharedMaterials = origMr.sharedMaterials != null ? (Material[])origMr.sharedMaterials.Clone() : Array.Empty<Material>();
                    mr.bounds = origMr.bounds;
                }
                var origSmr = original.GetComponent<SkinnedMeshRenderer>();
                if (origSmr != null)
                {
                    var smr = go.AddComponent<SkinnedMeshRenderer>();
                    smr.enabled = origSmr.enabled;
                    smr.sharedMaterial = origSmr.sharedMaterial;
                    smr.sharedMaterials = origSmr.sharedMaterials != null ? (Material[])origSmr.sharedMaterials.Clone() : Array.Empty<Material>();
                    smr.bounds = origSmr.bounds;
                }
                var origBox = original.GetComponent<BoxCollider>();
                if (origBox != null)
                {
                    var bc = go.AddComponent<BoxCollider>();
                    bc.enabled = origBox.enabled;
                    bc.isTrigger = origBox.isTrigger;
                    bc.center = origBox.center;
                    bc.size = origBox.size;
                }
                var origSphere = original.GetComponent<SphereCollider>();
                if (origSphere != null)
                {
                    var sc = go.AddComponent<SphereCollider>();
                    sc.enabled = origSphere.enabled;
                    sc.isTrigger = origSphere.isTrigger;
                    sc.center = origSphere.center;
                    sc.radius = origSphere.radius;
                }
                var origCap = original.GetComponent<CapsuleCollider>();
                if (origCap != null)
                {
                    var cc = go.AddComponent<CapsuleCollider>();
                    cc.enabled = origCap.enabled;
                    cc.isTrigger = origCap.isTrigger;
                    cc.center = origCap.center;
                    cc.radius = origCap.radius;
                    cc.height = origCap.height;
                }
                var origMeshCol = original.GetComponent<MeshCollider>();
                if (origMeshCol != null)
                {
                    var mc = go.AddComponent<MeshCollider>();
                    mc.enabled = origMeshCol.enabled;
                    mc.isTrigger = origMeshCol.isTrigger;
                    mc.sharedMesh = origMeshCol.sharedMesh;
                    mc.convex = origMeshCol.convex;
                }
                for (int i = 0; i < original.transform.childCount; i++)
                {
                    var childT = original.transform.GetChild(i);
                    if (childT != null && childT.gameObject != null)
                    {
                        var clonedChild = CloneHierarchy(childT.gameObject);
                        clonedChild.transform.SetParent(go.transform, false);
                    }
                }
            }
            return go;
        }
        public static GameObject Instantiate(GameObject original) => CloneHierarchy(original);
        public static GameObject Instantiate(GameObject original, Transform parent, bool worldPositionStays = false)
        {
            var go = CloneHierarchy(original);
            go.transform.SetParent(parent, worldPositionStays);
            return go;
        }
        public static GameObject Instantiate(GameObject original, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject(original?.name ?? "Clone");
            go.transform.position = position;
            go.transform.rotation = rotation;
            return go;
        }
        public static GameObject Instantiate(GameObject original, Vector3 position, Quaternion rotation, Transform parent)
        {
            var go = Instantiate(original, position, rotation);
            go.transform.SetParent(parent, true);
            return go;
        }
        public static T FindFirstObjectByType<T>() where T : Object => null;
        public static T FindAnyObjectByType<T>() where T : Object => null;
        public static T[] FindObjectsByType<T>(FindObjectsSortMode _) where T : Object => Array.Empty<T>();
    }

    public enum FindObjectsSortMode { None, InstanceID }

    public class ScriptableObject : Object
    {
        public static T CreateInstance<T>() where T : ScriptableObject, new() => new T();
    }

    public class TextAsset : Object
    {
        public string text { get; set; } = string.Empty;
        public byte[] bytes { get; set; } = Array.Empty<byte>();
    }

    public static class Resources
    {
        public static T Load<T>(string path) where T : Object => null;
        public static AsyncOperation UnloadUnusedAssets() => new AsyncOperation();
        public static ResourceRequest LoadAsync<T>(string path) where T : Object => new ResourceRequest();
        public static T GetBuiltinResource<T>(string path) where T : Object
        {
            if (typeof(T) == typeof(Font)) return new Font() as T;
            return null;
        }
    }

    public class AsyncOperation { }

    public class ResourceRequest
    {
        public bool isDone => true;
        public Object asset => null;
    }

    public class Component : Object
    {
        public GameObject gameObject { get; internal set; }
        public Transform transform => gameObject?.transform;

        /// <summary>Its object is being destroyed.</summary>
        protected internal virtual void OnGone() { }
        public override string name
        {
            get => gameObject != null ? gameObject.name : base.name;
            set { if (gameObject != null) gameObject.name = value; else base.name = value; }
        }

        public T GetComponent<T>() => gameObject != null ? gameObject.GetComponent<T>() : default;
        public T GetComponentInChildren<T>(bool includeInactive = false) => gameObject != null ? gameObject.GetComponentInChildren<T>(includeInactive) : default;
        public T GetComponentInParent<T>()
        {
            for (var at = transform; at != null; at = at.parent)
                if (at.gameObject.GetComponent<T>() is { } found) return found;
            return default;
        }
        public T[] GetComponentsInChildren<T>(bool includeInactive = false) => gameObject != null ? gameObject.GetComponentsInChildren<T>(includeInactive) : Array.Empty<T>();
        public void GetComponentsInChildren<T>(bool includeInactive, List<T> result)
        {
            result.Clear();
            result.AddRange(GetComponentsInChildren<T>(includeInactive));
        }
        public T[] GetComponents<T>() => gameObject != null ? gameObject.GetComponents<T>() : Array.Empty<T>();
    }

    public class Behaviour : Component
    {
        public bool enabled { get; set; } = true;
        public bool isActiveAndEnabled => enabled && (gameObject == null || gameObject.activeInHierarchy);
    }

    public class MonoBehaviour : Behaviour
    {
        public Coroutine StartCoroutine(IEnumerator routine) => new Coroutine();
        public void StopCoroutine(Coroutine routine) { }
        public void StopAllCoroutines() { }
    }

    public sealed class Coroutine { }

    public class Transform : Component, IEnumerable<Transform>
    {
        private readonly List<Transform> _children = new List<Transform>();
        public Transform parent { get; private set; }
        public Vector3 position { get; set; }
        public Vector3 localPosition { get; set; }
        public Quaternion rotation { get; set; } = Quaternion.identity;
        public Quaternion localRotation { get; set; } = Quaternion.identity;
        public Vector3 eulerAngles { get => Vector3.zero; set { } }
        public Vector3 localEulerAngles { get => Vector3.zero; set { } }
        public Vector3 localScale { get; set; } = Vector3.one;
        public Vector3 lossyScale => localScale;
        public Vector3 forward { get => Vector3.forward; set { } }
        public Vector3 right { get => Vector3.right; set { } }
        public Vector3 up { get => Vector3.up; set { } }
        public int childCount => _children.Count;
        public void SetAsFirstSibling() => MoveAmongSiblings(first: true);
        public void SetAsLastSibling() => MoveAmongSiblings(first: false);
        public int GetSiblingIndex() => parent == null ? 0 : parent._children.IndexOf(this);
        public void SetSiblingIndex(int index)
        {
            if (parent == null) return;
            parent._children.Remove(this);
            parent._children.Insert(Math.Min(index, parent._children.Count), this);
        }
        private void MoveAmongSiblings(bool first)
        {
            if (parent == null) return;
            parent._children.Remove(this);
            parent._children.Insert(first ? 0 : parent._children.Count, this);
        }

        public void SetParent(Transform p, bool worldPositionStays = true)
        {
            parent?._children.Remove(this);
            parent = p;
            p?._children.Add(this);
        }
        public Transform GetChild(int index) => _children[index];
        public Transform Find(string n) => _children.Find(c => c.name == n);
        public bool IsChildOf(Transform p)
        {
            for (var cur = this; cur != null; cur = cur.parent)
                if (cur == p) return true;
            return false;
        }
        public void SetPositionAndRotation(Vector3 pos, Quaternion rot) { position = pos; rotation = rot; }
        public void LookAt(Transform target) { }
        public void LookAt(Vector3 worldPosition) { }
        public void LookAt(Vector3 worldPosition, Vector3 worldUp) { }
        public void Rotate(Vector3 eulers, Space relativeTo = Space.Self) { }
        public void Rotate(float xAngle, float yAngle, float zAngle, Space relativeTo = Space.Self) { }
        public void Rotate(Vector3 axis, float angle, Space relativeTo = Space.Self) { }
        public Vector3 TransformPoint(Vector3 p) => position + p;
        public Vector3 TransformDirection(Vector3 d) => d;
        public Vector3 InverseTransformPoint(Vector3 p) => p - position;
        public Vector3 InverseTransformVector(Vector3 v) => v;
        public IEnumerator<Transform> GetEnumerator() => _children.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _children.GetEnumerator();
    }

    public class RectTransform : Transform
    {
        public enum Axis { Horizontal = 0, Vertical = 1 }
        public Vector2 anchorMin { get; set; }
        public Vector2 anchorMax { get; set; }
        public Vector2 anchoredPosition { get; set; }
        public Vector2 sizeDelta { get; set; }
        public Vector2 pivot { get; set; } = new Vector2(0.5f, 0.5f);
        public Vector2 offsetMin { get; set; }
        public Vector2 offsetMax { get; set; }
        public Rect rect => new Rect(0f, 0f, sizeDelta.x, sizeDelta.y);
        public void SetSizeWithCurrentAnchors(Axis axis, float size)
        {
            sizeDelta = axis == Axis.Horizontal
                ? new Vector2(size, sizeDelta.y)
                : new Vector2(sizeDelta.x, size);
        }
    }

    public static class RectTransformUtility
    {
        public static bool ScreenPointToLocalPointInRectangle(RectTransform rect, Vector2 screenPoint, Camera cam, out Vector2 localPoint)
        {
            localPoint = screenPoint;
            return rect != null;
        }
    }

    public sealed class GameObject : Object
    {
        private readonly List<Component> _components = new List<Component>();
        public Transform transform { get; private set; }
        public bool activeSelf { get; private set; } = true;
        public bool activeInHierarchy
        {
            get
            {
                if (!activeSelf) return false;
                for (var p = transform?.parent; p != null; p = p.parent)
                {
                    if (p.gameObject != null && !p.gameObject.activeSelf)
                        return false;
                }
                return true;
            }
        }
        public int layer { get; set; }
        public string tag { get; set; } = "Untagged";

        public GameObject() : this("GameObject") { }
        public GameObject(string name)
        {
            this.name = name;
            var tr = new Transform { gameObject = this, name = name };
            transform = tr;
            _components.Add(tr);
        }
        public GameObject(string name, params Type[] components) : this(name)
        {
            if (components == null) return;
            foreach (var t in components) AddComponent(t);
        }

        /// <summary>
        /// Hears of each object that goes on or off. In the engine a component of it, or of anything in it, gets OnDisable then, and here none
        /// does. A test that needs to know finds this by its name, since Unity has nothing like it.
        /// </summary>
        public static Action<GameObject> Switched;

        public void SetActive(bool value)
        {
            if (activeSelf == value) return;
            activeSelf = value;
            Switched?.Invoke(this);
        }

        public Component AddComponent(Type componentType)
        {
            if (typeof(RectTransform).IsAssignableFrom(componentType))
            {
                if (transform is RectTransform existingRt)
                    return existingRt;
                var prev = transform;
                var prevParent = prev?.parent;
                var rt = new RectTransform
                {
                    gameObject = this,
                    name = name,
                    position = prev != null ? prev.position : Vector3.zero,
                    localPosition = prev != null ? prev.localPosition : Vector3.zero,
                    rotation = prev != null ? prev.rotation : Quaternion.identity,
                    localRotation = prev != null ? prev.localRotation : Quaternion.identity,
                    localScale = prev != null ? prev.localScale : Vector3.one
                };
                if (prev != null)
                {
                    prev.SetParent(null, false);
                    while (prev.childCount > 0)
                        prev.GetChild(0).SetParent(rt, false);
                }
                if (prevParent != null)
                    rt.SetParent(prevParent, false);
                transform = rt;
                _components[0] = rt;
                return rt;
            }
            var inst = (Component)Activator.CreateInstance(componentType);
            inst.gameObject = this;
            inst.name = name;
            _components.Add(inst);
            if (inst is Camera cam)
                Camera.Register(cam);
            return inst;
        }

        public T AddComponent<T>() where T : Component, new() => (T)AddComponent(typeof(T));

        internal void RemoveComponentInternal(Component comp)
        {
            if (comp != null && comp != transform)
            {
                if (comp is Camera cam)
                    Camera.Unregister(cam);
                _components.Remove(comp);
            }
        }

        public T GetComponent<T>()
        {
            for (int i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T match) return match;
            }
            return default;
        }
        public T[] GetComponents<T>()
        {
            var res = new List<T>();
            for (int i = 0; i < _components.Count; i++)
            {
                if (_components[i] is T match) res.Add(match);
            }
            return res.ToArray();
        }
        public T GetComponentInChildren<T>(bool includeInactive = false)
        {
            var all = GetComponentsInChildren<T>(includeInactive);
            return all.Length > 0 ? all[0] : default;
        }
        public T[] GetComponentsInChildren<T>(bool includeInactive = false)
        {
            var res = new List<T>();
            CollectComponentsRecursive(this, includeInactive, res);
            return res.ToArray();
        }
        private static void CollectComponentsRecursive<T>(GameObject go, bool includeInactive, List<T> acc)
        {
            if (go == null || (!includeInactive && !go.activeSelf)) return;
            for (int i = 0; i < go._components.Count; i++)
            {
                if (go._components[i] is T match) acc.Add(match);
            }
            if (go.transform == null) return;
            for (int c = 0; c < go.transform.childCount; c++)
            {
                CollectComponentsRecursive(go.transform.GetChild(c)?.gameObject, includeInactive, acc);
            }
        }

        public static GameObject CreatePrimitive(PrimitiveType type)
        {
            var go = new GameObject(type.ToString());
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>();
            go.AddComponent<BoxCollider>();
            return go;
        }
    }

    public class Shader : Object
    {
        public bool isSupported => true;
        public static Shader Find(string name) => new Shader { name = name };
    }

    public class Material : Object
    {
        public Shader shader { get; set; }
        public Color color { get; set; } = Color.white;
        public Texture mainTexture { get; set; }
        public Vector2 mainTextureScale { get; set; } = Vector2.one;
        public Vector2 mainTextureOffset { get; set; } = Vector2.zero;
        public int renderQueue { get; set; }
        public Material(Shader shader) { this.shader = shader; }
        private readonly Dictionary<string, Color> _colors = new Dictionary<string, Color>();
        private readonly Dictionary<string, float> _floats = new Dictionary<string, float>();
        private readonly Dictionary<string, Texture> _textures = new Dictionary<string, Texture>();
        private readonly HashSet<string> _keywords = new HashSet<string>();
        public Material(Material source)
        {
            this.shader = source?.shader;
            this.color = source != null ? source.color : Color.white;
            if (source != null) _colors = new Dictionary<string, Color>(source._colors);
            if (source != null) _floats = new Dictionary<string, float>(source._floats);
            if (source != null) _textures = new Dictionary<string, Texture>(source._textures);
            if (source != null) _keywords = new HashSet<string>(source._keywords);
        }
        public bool HasProperty(string name) => true;
        public Color GetColor(string name) => _colors.TryGetValue(name, out Color set) ? set : color;
        public float GetFloat(string name) => _floats.TryGetValue(name, out float set) ? set : 0f;
        public Texture GetTexture(string name) => _textures.TryGetValue(name, out Texture set) ? set : null;
        public Vector2 GetTextureScale(string name) => Vector2.one;
        public Vector2 GetTextureOffset(string name) => Vector2.zero;
        public string[] shaderKeywords { get => new List<string>(_keywords).ToArray(); set { _keywords.Clear(); if (value != null) _keywords.UnionWith(value); } }
        public bool IsKeywordEnabled(string keyword) => _keywords.Contains(keyword);
        public void SetColor(string name, Color value) { _colors[name] = value; }
        public void SetFloat(string name, float value) { _floats[name] = value; }
        public void SetInt(string name, int value) { _floats[name] = value; }
        public void SetVector(string name, Vector4 value) { }
        public void SetTexture(string name, Texture value) { _textures[name] = value; }
        public void SetTextureScale(string name, Vector2 value) { }
        public void SetTextureOffset(string name, Vector2 value) { }
        public void CopyPropertiesFromMaterial(Material mat) { }
        public void EnableKeyword(string keyword) { _keywords.Add(keyword); }
        public void DisableKeyword(string keyword) { _keywords.Remove(keyword); }
        private readonly Dictionary<string, string> _tags = new Dictionary<string, string>();
        public void SetOverrideTag(string tag, string val) { _tags[tag] = val; }
        public string GetTag(string tag, bool searchFallbacks) => _tags.TryGetValue(tag, out string set) ? set : string.Empty;
    }

    public enum TextureWrapMode { Repeat, Clamp, Mirror, MirrorOnce }
    public enum FilterMode { Point, Bilinear, Trilinear }
    public enum TextureFormat { RGB24, RGBA32, ARGB32 }

    public class Texture : Object
    {
        public int width { get; set; }
        public int height { get; set; }
        public int anisoLevel { get; set; }
        public TextureWrapMode wrapMode { get; set; }
        public FilterMode filterMode { get; set; }
    }
    public class Texture2D : Texture
    {
        private Color32[] _pixels32;
        public Texture2D(int width, int height) { this.width = width; this.height = height; }
        public Texture2D(int width, int height, TextureFormat textureFormat, bool mipChain) : this(width, height) { }
        public Texture2D(int width, int height, TextureFormat textureFormat, bool mipChain, bool linear) : this(width, height) { }
        public static Texture2D whiteTexture { get; } = new Texture2D(4, 4);
        public bool isReadable { get; set; } = true;
        public void SetPixel(int x, int y, Color color) { }
        public void SetPixels32(Color32[] colors) { _pixels32 = colors; }
        public Color32[] GetPixels32() => _pixels32 ?? new Color32[Math.Max(1, width * height)];
        public Color GetPixelBilinear(float u, float v) => Color.black;
        public void ReadPixels(Rect source, int destX, int destY, bool recalculateMipMaps = true) { }
        public void Apply(bool updateMipmaps = true, bool makeNoLongerReadable = false) { }
    }

    public enum RenderTextureFormat { ARGB32 = 0, Default = 7 }

    public class RenderTexture : Texture
    {
        public int depth { get; set; }
        public int antiAliasing { get; set; } = 1;
        public RenderTextureFormat format { get; set; }
        public RenderTexture(int width, int height, int depth, RenderTextureFormat format = RenderTextureFormat.ARGB32)
        {
            this.width = width;
            this.height = height;
            this.depth = depth;
            this.format = format;
        }
        public static RenderTexture active { get; set; }
        public bool Create() => true;
        public void Release() { }
    }

    public static class SystemInfo
    {
        public static Rendering.GraphicsDeviceType graphicsDeviceType => Rendering.GraphicsDeviceType.Null;
    }

    public static class ColorUtility
    {
        public static bool TryParseHtmlString(string htmlString, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrWhiteSpace(htmlString)) return false;
            string s = htmlString.Trim();
            if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length != 6 && s.Length != 8) return false;
            if (!byte.TryParse(s.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out byte r)) return false;
            if (!byte.TryParse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out byte g)) return false;
            if (!byte.TryParse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out byte b)) return false;
            byte a = 255;
            if (s.Length == 8 && !byte.TryParse(s.Substring(6, 2), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out a)) return false;
            color = new Color(r / 255f, g / 255f, b / 255f, a / 255f);
            return true;
        }
    }

    public static class ImageConversion
    {
        public static byte[] EncodeToJPG(this Texture2D tex, int quality = 75) => new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        public static byte[] EncodeToPNG(this Texture2D tex) => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    }

    public enum SpriteMeshType { FullRect, Tight }

    public class Sprite : Object
    {
        public Texture2D texture { get; private set; }
        public Rect rect { get; private set; }
        public Vector4 border { get; private set; }
        public float pixelsPerUnit { get; private set; } = 100f;

        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float pixelsPerUnit = 100f) =>
            new Sprite { texture = texture, rect = rect, pixelsPerUnit = pixelsPerUnit };

        public static Sprite Create(
            Texture2D texture,
            Rect rect,
            Vector2 pivot,
            float pixelsPerUnit,
            uint extrude,
            SpriteMeshType meshType,
            Vector4 border) =>
            new Sprite { texture = texture, rect = rect, pixelsPerUnit = pixelsPerUnit, border = border };
    }

    public class Mesh : Object
    {
        public Rendering.IndexFormat indexFormat { get; set; }
        public Vector3[] vertices { get; set; }
        public Vector3[] normals { get; set; }
        public Vector2[] uv { get; set; }
        public Color[] colors { get; set; }
        public int[] triangles { get; set; }
        public Bounds bounds { get; set; }
        public void SetVertices(List<Vector3> inVertices) => vertices = inVertices?.ToArray();
        public void SetNormals(List<Vector3> inNormals) => normals = inNormals?.ToArray();
        public void SetUVs(int channel, List<Vector2> uvs) => uv = uvs?.ToArray();
        public void SetColors(List<Color> inColors) => colors = inColors?.ToArray();
        public void SetTriangles(List<int> triangles, int submesh) => this.triangles = triangles?.ToArray();
        public void RecalculateNormals() { }
        public void RecalculateBounds() { }
        public void Clear() { }
    }

    public class MeshFilter : Component
    {
        public Mesh sharedMesh { get; set; }
        public Mesh mesh { get => sharedMesh; set => sharedMesh = value; }
    }

    public class Renderer : Component
    {
        public bool enabled { get; set; } = true;
        public Material sharedMaterial { get; set; }
        public Material material { get => sharedMaterial; set => sharedMaterial = value; }
        public Material[] sharedMaterials { get; set; } = Array.Empty<Material>();
        public Bounds bounds { get; set; }
        public Rendering.ShadowCastingMode shadowCastingMode { get; set; }
        public bool receiveShadows { get; set; } = true;
        public bool forceRenderingOff { get; set; }
    }

    public class MeshRenderer : Renderer { }
    public class SkinnedMeshRenderer : Renderer
    {
        public Mesh sharedMesh { get; set; }
        public void BakeMesh(Mesh mesh, bool useScale) { }
    }

    public enum LineAlignment { View, TransformZ }

    public class LineRenderer : Renderer
    {
        public LineAlignment alignment { get; set; }
        public int positionCount { get; set; }
        public float startWidth { get; set; }
        public float endWidth { get; set; }
        public Color startColor { get; set; }
        public Color endColor { get; set; }
        public bool useWorldSpace { get; set; } = true;
        public bool loop { get; set; }
        public void SetPosition(int index, Vector3 position) { }
        public void SetPositions(Vector3[] positions) { }
    }

    public class ParticleSystem : Component
    {
        public void Play() { }
        public void Stop() { }
    }
    public class ParticleSystemRenderer : Renderer { }

    public class Collider : Component
    {
        public bool enabled { get; set; } = true;
        public bool isTrigger { get; set; }
        public virtual Bounds bounds => default;
        /// <summary>The box around it in the world. Turns are left out, as is what a parent does to a child.</summary>
        protected Bounds Around(Vector3 center, Vector3 size) =>
            new Bounds(transform.position + Vector3.Scale(center, transform.lossyScale), Vector3.Scale(size, transform.lossyScale));
    }
    public class BoxCollider : Collider
    {
        public Vector3 center { get; set; }
        public Vector3 size { get; set; } = Vector3.one;
        public override Bounds bounds => Around(center, size);
    }
    public class SphereCollider : Collider { public Vector3 center { get; set; } public float radius { get; set; } = 0.5f; }
    public class CapsuleCollider : Collider
    {
        public Vector3 center { get; set; }
        public float radius { get; set; } = 0.5f;
        public float height { get; set; } = 2f;
        public override Bounds bounds => Around(center, new Vector3(radius * 2f, height, radius * 2f));
    }
    public class MeshCollider : Collider { public Mesh sharedMesh { get; set; } public bool convex { get; set; } }

    public class CharacterController : Collider
    {
        public float height { get; set; } = 1.8f;
        public float radius { get; set; } = 0.35f;
        public Vector3 center { get; set; }
        public float stepOffset { get; set; } = 0.3f;
        public float slopeLimit { get; set; } = 45f;
        public float skinWidth { get; set; } = 0.08f;
        public float minMoveDistance { get; set; }
        public bool isGrounded => true;
        public Vector3 velocity => Vector3.zero;
        public CollisionFlags Move(Vector3 motion) { transform.position += motion; return CollisionFlags.Below; }
    }

    public class Camera : Behaviour
    {
        public void Render() { }

        private static readonly List<Camera> RegisteredCameras = new List<Camera>();

        internal static void Register(Camera cam)
        {
            if (cam != null && !RegisteredCameras.Contains(cam))
                RegisteredCameras.Add(cam);
        }

        internal static void Unregister(Camera cam)
        {
            if (cam != null)
                RegisteredCameras.Remove(cam);
        }

        public static Camera main
        {
            get
            {
                for (int i = 0; i < RegisteredCameras.Count; i++)
                {
                    var c = RegisteredCameras[i];
                    if (c != null && c.enabled && c.gameObject != null &&
                        c.gameObject.activeInHierarchy && c.gameObject.tag == "MainCamera")
                    {
                        return c;
                    }
                }
                return null;
            }
        }
        public float fieldOfView { get; set; } = 60f;
        public float nearClipPlane { get; set; } = 0.1f;
        public float farClipPlane { get; set; } = 2000f;
        public CameraClearFlags clearFlags { get; set; }
        public Color backgroundColor { get; set; }
        public int cullingMask { get; set; } = -1;
        public float depth { get; set; }
        public RenderTexture targetTexture { get; set; }
        public Ray ScreenPointToRay(Vector3 pos) => new Ray(transform.position, Vector3.forward);
        public Vector3 WorldToScreenPoint(Vector3 position) => new Vector3(960f, 540f, 10f);
    }

    public class Light : Behaviour
    {
        public LightType type { get; set; }
        public Color color { get; set; } = Color.white;
        public float intensity { get; set; } = 1f;
        public float range { get; set; } = 10f;
        public float spotAngle { get; set; } = 45f;
        public LightShadows shadows { get; set; }
        public float shadowStrength { get; set; } = 1f;
    }

    public enum AnimatorCullingMode { AlwaysAnimate = 0, CullUpdateTransforms = 1, CullCompletely = 2 }

    public static class GUIUtility
    {
        public static string systemCopyBuffer { get; set; } = string.Empty;
    }
    public enum HumanBodyBones
    {
        Hips, LeftUpperLeg, RightUpperLeg, LeftLowerLeg, RightLowerLeg, LeftFoot, RightFoot,
        Spine, Chest, UpperChest, Neck, Head,
        LeftShoulder, RightShoulder, LeftUpperArm, RightUpperArm, LeftLowerArm, RightLowerArm, LeftHand, RightHand, LeftToes, RightToes
    }

    public class Animation : Behaviour
    {
        public void Stop() { }
    }

    public class Animator : Behaviour
    {
        public RuntimeAnimatorController runtimeAnimatorController { get; set; }
        public Avatar avatar { get; set; }
        public bool applyRootMotion { get; set; }
        public AnimatorCullingMode cullingMode { get; set; }
        public bool isHuman => avatar != null && avatar.isHuman;
        public float speed { get; set; } = 1f;
        public static int StringToHash(string name) => name?.GetHashCode() ?? 0;
        public Transform GetBoneTransform(HumanBodyBones humanBoneId) => transform;
        public void Play(string stateName, int layer = -1, float normalizedTime = float.NegativeInfinity) { }
        public void CrossFadeInFixedTime(string stateName, float fixedTransitionDuration, int layer = -1) { }
        public void Update(float deltaTime) { }
        public void SetFloat(string name, float value) { }
        public void SetFloat(int id, float value) { }
        public void SetFloat(int id, float value, float dampTime, float deltaTime) { }
        public void SetBool(string name, bool value) { }
        public void SetBool(int id, bool value) { }
        public void SetTrigger(string name) { }
        public void SetTrigger(int id) { }
    }
    public class RuntimeAnimatorController : Object
    {
        public AnimationClip[] animationClips { get; set; } = Array.Empty<AnimationClip>();
    }
    public class Avatar : Object { public bool isValid => true; public bool isHuman => true; }
    public enum AnimatorControllerParameterType { Float = 1, Int = 3, Bool = 4, Trigger = 9 }
    public class Motion : Object { }
    public class AnimationClip : Motion
    {
        public void SetCurve(string relativePath, Type type, string propertyName, AnimationCurve curve) { }
    }
    public struct Keyframe
    {
        public float time, value;
        public Keyframe(float t, float v) { time = t; value = v; }
    }
    public class AnimationCurve
    {
        public int AddKey(Keyframe key) => 0;
        public static AnimationCurve Constant(float timeStart, float timeEnd, float value) => new AnimationCurve();
    }

    public class AudioClip : Object
    {
        public float length { get; private set; }
        public static AudioClip Create(string name, int lengthSamples, int channels, int frequency, bool stream) =>
            new AudioClip { name = name, length = frequency > 0 ? (float)lengthSamples / frequency : 0f };
        public bool SetData(float[] data, int offsetSamples) => true;
    }

    public class AudioListener : Behaviour { public static float volume { get; set; } = 1f; }

    public class AudioSource : Behaviour
    {
        public AudioClip clip { get; set; }
        public float volume { get; set; } = 1f;
        public float pitch { get; set; } = 1f;
        public bool loop { get; set; }
        public bool playOnAwake { get; set; }
        public float spatialBlend { get; set; }
        public float minDistance { get; set; } = 1f;
        public float maxDistance { get; set; } = 50f;
        public AudioRolloffMode rolloffMode { get; set; }
        public bool isPlaying { get; private set; }
        public void Play() => isPlaying = true;
        public void Stop() => isPlaying = false;
        public void PlayOneShot(AudioClip clip, float volumeScale = 1f) { }
    }

    public enum RenderMode { ScreenSpaceOverlay, ScreenSpaceCamera, WorldSpace }
    public class Canvas : Behaviour
    {
        public RenderMode renderMode { get; set; }
        public float scaleFactor { get; set; } = 1f;
        public bool vertexColorAlwaysGammaSpace { get; set; }
        public int sortingOrder { get; set; }
        private bool _overrideSorting;
        /// <summary>Whether a canvas in another one has an order of its own. The engine does not take it while the object is off.</summary>
        public bool overrideSorting
        {
            get => _overrideSorting;
            set { if (gameObject.activeInHierarchy) _overrideSorting = value; }
        }
        public Camera worldCamera { get; set; }
        /// <summary>The highest one, this one included.</summary>
        public Canvas rootCanvas
        {
            get
            {
                var root = this;
                for (var at = transform.parent; at != null; at = at.parent)
                    if (at.GetComponent<Canvas>() is { } found) root = found;
                return root;
            }
        }
        public static void ForceUpdateCanvases() { }
    }
    /// <summary>It multiplies what a graphic draws. The graphic's own color is not changed.</summary>
    public sealed class CanvasRenderer : Component
    {
        private Color _color = Color.white;
        public Color GetColor() => _color;
        public void SetColor(Color color) => _color = color;
    }
    public class CanvasGroup : Behaviour
    {
        public float alpha { get; set; } = 1f;
        public bool interactable { get; set; } = true;
        public bool blocksRaycasts { get; set; } = true;
    }
    public class Font : Object
    {
        public static Font CreateDynamicFontFromOSFont(string fontname, int size) => new Font { name = fontname };
        public static Font CreateDynamicFontFromOSFont(string[] fontnames, int size) => new Font();
    }

    namespace Rendering
    {
        public enum IndexFormat { UInt16 = 0, UInt32 = 1 }
        public enum ShadowCastingMode { Off, On, TwoSided, ShadowsOnly }
        public enum AmbientMode { Skybox, Trilight, Flat, Custom }
        public enum BlendMode { Zero = 0, One = 1, DstColor = 2, SrcColor = 3, OneMinusDstColor = 4, SrcAlpha = 5, OneMinusSrcColor = 6, DstAlpha = 7, OneMinusDstAlpha = 8, SrcAlphaSaturate = 9, OneMinusSrcAlpha = 10 }
        public enum RenderQueue { Background = 1000, Geometry = 2000, AlphaTest = 2450, GeometryLast = 2500, Transparent = 3000, Overlay = 4000 }
        public class RenderPipelineAsset : ScriptableObject { }
        public static class GraphicsSettings
        {
            public static RenderPipelineAsset defaultRenderPipeline { get; set; }
        }
    }

    namespace Networking
    {
        public class DownloadHandler : IDisposable
        {
            private string _text = string.Empty;
            private byte[] _data = Array.Empty<byte>();
            public string text { get => GetText(); set => _text = value; }
            public byte[] data { get => GetData(); set => _data = value; }
            protected virtual byte[] GetData() => _data;
            protected virtual string GetText() => _text;
            protected virtual bool ReceiveData(byte[] data, int dataLength) => true;
            protected virtual void ReceiveContentLengthHeader(ulong contentLength) { }
            protected virtual void CompleteContent() { }
            public virtual void Dispose() { }
        }
        public class DownloadHandlerBuffer : DownloadHandler { }
        public class DownloadHandlerFile : DownloadHandler
        {
            public bool removeFileOnAbort { get; set; }
            public DownloadHandlerFile(string path) { }
            public DownloadHandlerFile(string path, bool append) { }
        }
        public class DownloadHandlerScript : DownloadHandler
        {
            public DownloadHandlerScript() { }
            public DownloadHandlerScript(byte[] preallocatedBuffer) { }
        }
        public class UploadHandler : IDisposable { public void Dispose() { } }
        public class UploadHandlerRaw : UploadHandler
        {
            public string contentType { get; set; }
            public UploadHandlerRaw(byte[] data) { }
        }

        public sealed class UnityWebRequestAsyncOperation
        {
            public bool isDone => true;
            public event Action<UnityWebRequestAsyncOperation> completed
            {
                add => value?.Invoke(this);
                remove { }
            }
        }

        public class UnityWebRequest : IDisposable
        {
            public enum Result { InProgress, Success, ConnectionError, ProtocolError, DataProcessingError }
            public const string kHttpVerbGET = "GET";
            public const string kHttpVerbPOST = "POST";

            public string url { get; set; }
            public string method { get; set; }
            public UploadHandler uploadHandler { get; set; }
            public DownloadHandler downloadHandler { get; set; }
            public int timeout { get; set; }
            public int redirectLimit { get; set; } = 32;
            public bool aborted { get; private set; }
            public long responseCode { get; set; } = 200;
            public float downloadProgress { get; set; } = 1f;
            public ulong downloadedBytes { get; set; }
            public Result result { get; set; } = Result.Success;
            public string error { get; set; }

            public UnityWebRequest() { }
            public UnityWebRequest(string url, string method) { this.url = url; this.method = method; }
            public static UnityWebRequest Get(string uri) => new UnityWebRequest(uri, kHttpVerbGET) { downloadHandler = new DownloadHandlerBuffer() };
            public void SetRequestHeader(string name, string value) { }
            public string GetResponseHeader(string name) => null;
            public Dictionary<string, string> GetResponseHeaders() => new Dictionary<string, string>();
            public void Abort() { aborted = true; }
            public UnityWebRequestAsyncOperation SendWebRequest() => new UnityWebRequestAsyncOperation();
            public void Dispose() { uploadHandler?.Dispose(); downloadHandler?.Dispose(); }
        }
    }
}

namespace UnityEngine.SceneManagement
{
    public struct Scene { }
    public static class SceneManager
    {
        public static Scene CreateScene(string sceneName) => default;
        public static Scene GetActiveScene() => default;
        public static bool SetActiveScene(Scene scene) => true;
        public static AsyncOperation UnloadSceneAsync(Scene scene) => new AsyncOperation();
    }
}

namespace UnityEngine.Rendering
{
    public enum GraphicsDeviceType
    {
        Direct3D11 = 2,
        Null = 4
    }
}

