using System.Numerics;

namespace AssetRipper.Processing.StaticMeshes;

/// <summary>
/// A double precision affine transformation using the column vector convention, ie <c>p' = M * p</c>.
/// </summary>
/// <remarks>
/// Static batching stores vertices in world space as single precision floats.
/// Inverting the object transformation in double precision avoids adding further rounding error.
/// </remarks>
internal readonly struct AffineTransform
{
	public readonly double M00, M01, M02, M03;
	public readonly double M10, M11, M12, M13;
	public readonly double M20, M21, M22, M23;

	public AffineTransform(
		double m00, double m01, double m02, double m03,
		double m10, double m11, double m12, double m13,
		double m20, double m21, double m22, double m23)
	{
		M00 = m00; M01 = m01; M02 = m02; M03 = m03;
		M10 = m10; M11 = m11; M12 = m12; M13 = m13;
		M20 = m20; M21 = m21; M22 = m22; M23 = m23;
	}

	public static AffineTransform Identity { get; } = new(
		1, 0, 0, 0,
		0, 1, 0, 0,
		0, 0, 1, 0);

	/// <summary>
	/// Creates the same matrix as Unity's <c>Matrix4x4.TRS</c>: scale, then rotate, then translate.
	/// </summary>
	public static AffineTransform FromTrs(Vector3 position, Quaternion rotation, Vector3 scale)
	{
		double x = rotation.X;
		double y = rotation.Y;
		double z = rotation.Z;
		double w = rotation.W;

		double r00 = 1 - 2 * (y * y + z * z);
		double r01 = 2 * (x * y - z * w);
		double r02 = 2 * (x * z + y * w);
		double r10 = 2 * (x * y + z * w);
		double r11 = 1 - 2 * (x * x + z * z);
		double r12 = 2 * (y * z - x * w);
		double r20 = 2 * (x * z - y * w);
		double r21 = 2 * (y * z + x * w);
		double r22 = 1 - 2 * (x * x + y * y);

		return new(
			r00 * scale.X, r01 * scale.Y, r02 * scale.Z, position.X,
			r10 * scale.X, r11 * scale.Y, r12 * scale.Z, position.Y,
			r20 * scale.X, r21 * scale.Y, r22 * scale.Z, position.Z);
	}

	/// <summary>
	/// Composes two transformations. The result applies <paramref name="b"/> first, then <paramref name="a"/>.
	/// </summary>
	public static AffineTransform operator *(AffineTransform a, AffineTransform b)
	{
		return new(
			a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
			a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
			a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
			a.M00 * b.M03 + a.M01 * b.M13 + a.M02 * b.M23 + a.M03,

			a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
			a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
			a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
			a.M10 * b.M03 + a.M11 * b.M13 + a.M12 * b.M23 + a.M13,

			a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
			a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
			a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22,
			a.M20 * b.M03 + a.M21 * b.M13 + a.M22 * b.M23 + a.M23);
	}

	/// <summary>
	/// The determinant of the linear part. A negative value indicates a mirroring transformation.
	/// </summary>
	public double Determinant =>
		M00 * (M11 * M22 - M12 * M21)
		- M01 * (M10 * M22 - M12 * M20)
		+ M02 * (M10 * M21 - M11 * M20);

	/// <summary>
	/// The Frobenius norm of the linear part, which is an upper bound for the largest scale factor.
	/// </summary>
	public double LinearNorm => Math.Sqrt(
		M00 * M00 + M01 * M01 + M02 * M02
		+ M10 * M10 + M11 * M11 + M12 * M12
		+ M20 * M20 + M21 * M21 + M22 * M22);

	public bool TryInvert(out AffineTransform inverse)
	{
		double determinant = Determinant;
		double norm = LinearNorm;
		if (!double.IsFinite(determinant) || !double.IsFinite(norm) || Math.Abs(determinant) <= 1e-12 * norm * norm * norm)
		{
			inverse = default;
			return false;
		}

		double inverseDeterminant = 1.0 / determinant;
		double i00 = (M11 * M22 - M12 * M21) * inverseDeterminant;
		double i01 = (M02 * M21 - M01 * M22) * inverseDeterminant;
		double i02 = (M01 * M12 - M02 * M11) * inverseDeterminant;
		double i10 = (M12 * M20 - M10 * M22) * inverseDeterminant;
		double i11 = (M00 * M22 - M02 * M20) * inverseDeterminant;
		double i12 = (M02 * M10 - M00 * M12) * inverseDeterminant;
		double i20 = (M10 * M21 - M11 * M20) * inverseDeterminant;
		double i21 = (M01 * M20 - M00 * M21) * inverseDeterminant;
		double i22 = (M00 * M11 - M01 * M10) * inverseDeterminant;

		inverse = new(
			i00, i01, i02, -(i00 * M03 + i01 * M13 + i02 * M23),
			i10, i11, i12, -(i10 * M03 + i11 * M13 + i12 * M23),
			i20, i21, i22, -(i20 * M03 + i21 * M13 + i22 * M23));
		return true;
	}

	public Vector3 TransformPoint(Vector3 point)
	{
		double x = point.X;
		double y = point.Y;
		double z = point.Z;
		return new Vector3(
			(float)(M00 * x + M01 * y + M02 * z + M03),
			(float)(M10 * x + M11 * y + M12 * z + M13),
			(float)(M20 * x + M21 * y + M22 * z + M23));
	}

	/// <summary>
	/// Transforms a direction by the linear part and normalizes the result.
	/// </summary>
	/// <remarks>
	/// A zero vector is returned unchanged.
	/// </remarks>
	public Vector3 TransformDirectionNormalized(Vector3 direction)
	{
		double x = direction.X;
		double y = direction.Y;
		double z = direction.Z;
		return Normalize(
			M00 * x + M01 * y + M02 * z,
			M10 * x + M11 * y + M12 * z,
			M20 * x + M21 * y + M22 * z);
	}

	/// <summary>
	/// Transforms a direction by the transpose of the linear part and normalizes the result.
	/// </summary>
	/// <remarks>
	/// If this is the transformation that produced a normal (by its inverse transpose), this undoes it.
	/// </remarks>
	public Vector3 TransformByTransposeNormalized(Vector3 direction)
	{
		double x = direction.X;
		double y = direction.Y;
		double z = direction.Z;
		return Normalize(
			M00 * x + M10 * y + M20 * z,
			M01 * x + M11 * y + M21 * z,
			M02 * x + M12 * y + M22 * z);
	}

	private static Vector3 Normalize(double x, double y, double z)
	{
		double length = Math.Sqrt(x * x + y * y + z * z);
		if (length > 0 && double.IsFinite(length))
		{
			return new Vector3((float)(x / length), (float)(y / length), (float)(z / length));
		}
		else
		{
			return new Vector3((float)x, (float)y, (float)z);
		}
	}
}
