using System;

namespace SierpinskiRender.Rendering
{
    // Minimal Vector3 to avoid extra dependencies in .NET Framework projects
    public struct Vector3
    {
        public float X;
        public float Y;
        public float Z;

        public Vector3(float x, float y, float z)
        {
            X = x; Y = y; Z = z;
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3 operator /(Vector3 a, float s) => new Vector3(a.X / s, a.Y / s, a.Z / s);
        public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => new Vector3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
    }

    internal static class Matrix
    {
        // Returns a 3x3 rotation (yaw around Y, pitch around X). Roll not needed for this demo.
        public static void YawPitch(float yaw, float pitch, out float m11, out float m12, out float m13,
                                                      out float m21, out float m22, out float m23,
                                                      out float m31, out float m32, out float m33)
        {
            // Yaw (around Y)
            float cy = (float)Math.Cos(yaw);
            float sy = (float)Math.Sin(yaw);
            // Pitch (around X)
            float cp = (float)Math.Cos(pitch);
            float sp = (float)Math.Sin(pitch);

            // Combined R = Rx(pitch) * Ry(yaw)
            m11 = cy;
            m12 = 0;
            m13 = -sy;

            m21 = sy * sp;
            m22 = cp;
            m23 = cy * sp;

            m31 = sy * cp;
            m32 = -sp;
            m33 = cy * cp;
        }

        public static Vector3 Transform(Vector3 v,
            float m11, float m12, float m13,
            float m21, float m22, float m23,
            float m31, float m32, float m33)
        {
            return new Vector3(
                v.X * m11 + v.Y * m12 + v.Z * m13,
                v.X * m21 + v.Y * m22 + v.Z * m23,
                v.X * m31 + v.Y * m32 + v.Z * m33
            );
        }
    }
}
