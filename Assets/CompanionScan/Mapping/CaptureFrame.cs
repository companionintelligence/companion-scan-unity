using System;
using UnityEngine;

namespace CompanionScan.Mapping
{
    [Serializable]
    public class CaptureFrame
    {
        public string id;
        public string sessionId;
        public int frameIndex;
        public double timestamp;
        public byte[] jpegBytes;
        public int imageWidth;
        public int imageHeight;
        public Pose cameraPose;
        public Matrix4x4 cameraIntrinsics;

        /// <summary>
        /// A focal length at or below this (pixels) is not a real camera: the identity matrix, which
        /// stands in for "no intrinsics" in some callers, has one pixel, and a normalised matrix has
        /// a value near one. Either would give every pixel a nearly sideways ray.
        /// </summary>
        public const float MinFocalLengthPixels = 1f;

        /// <summary>
        /// True when the matrix holds pixel intrinsics: both focal lengths (m00 and m11) are finite
        /// and above <see cref="MinFocalLengthPixels"/>. The zero matrix means "unknown".
        /// </summary>
        public bool HasIntrinsics
        {
            get
            {
                return IsPixelFocalLength(cameraIntrinsics.m00) && IsPixelFocalLength(cameraIntrinsics.m11);
            }
        }

        private static bool IsPixelFocalLength(float focalLength)
        {
            return focalLength > MinFocalLengthPixels && !float.IsInfinity(focalLength);
        }

        /// <summary>Validate the pose and the lens together before using a frame for geometry.
        /// Quest and desktop webcams can explicitly report an unknown lens. They still have a usable pose.</summary>
        public bool HasValidGeometry
        {
            get
            {
                var q = cameraPose.rotation;
                var normSquared = Quaternion.Dot(q, q);
                if (!float.IsFinite(cameraPose.position.sqrMagnitude) || !float.IsFinite(normSquared) ||
                    Mathf.Abs(normSquared - 1f) > 0.002f)
                {
                    return false;
                }

                var k = cameraIntrinsics;
                // The camera contract is a pinhole with no skew. Matrix padding may be zero or identity.
                if (k.m01 != 0 || k.m03 != 0 || k.m10 != 0 || k.m13 != 0 ||
                    k.m20 != 0 || k.m21 != 0 || k.m23 != 0 || k.m30 != 0 || k.m31 != 0 || k.m32 != 0 ||
                    (k.m22 != 0 && k.m22 != 1) || (k.m33 != 0 && k.m33 != 1))
                {
                    return false;
                }
                if ((k.m00 == 0 || k.m00 == 1) && k.m11 == k.m00 && k.m02 == 0 && k.m12 == 0)
                {
                    return true;
                }
                return HasIntrinsics && imageWidth > 0 && imageHeight > 0 &&
                       k.m02 >= 0 && k.m02 < imageWidth && k.m12 >= 0 && k.m12 < imageHeight;
            }
        }

        public static CaptureFrame Create(byte[] bytes, int width, int height, Pose pose, Matrix4x4 intrinsics)
        {
            return new CaptureFrame
            {
                timestamp = Time.timeAsDouble,
                jpegBytes = bytes,
                imageWidth = width,
                imageHeight = height,
                cameraPose = pose,
                cameraIntrinsics = intrinsics
            };
        }
    }
}
