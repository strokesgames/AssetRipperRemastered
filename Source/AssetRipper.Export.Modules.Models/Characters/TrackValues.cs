using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters;

/// <summary>
/// The arithmetic of the three kinds of values that a <see cref="KeyedTrack{T}"/> can hold: <see cref="Vector3"/> for positions
/// and scales, <see cref="Quaternion"/> for rotations and <see cref="ArraySegment{T}"/> of <see cref="float"/> for the weights
/// of all blend shape targets of one mesh.
/// </summary>
internal static class TrackValues
{
	/// <summary>
	/// The value between two keys, as glTF defines it.
	/// </summary>
	public static T Interpolate<T>(T from, T to, float amount) where T : struct
	{
		if (typeof(T) == typeof(Vector3))
		{
			return (T)(object)Vector3.Lerp((Vector3)(object)from, (Vector3)(object)to, amount);
		}
		else if (typeof(T) == typeof(Quaternion))
		{
			return (T)(object)Quaternion.Slerp((Quaternion)(object)from, (Quaternion)(object)to, amount);
		}
		else
		{
			ArraySegment<float> fromWeights = AsWeights(from);
			ArraySegment<float> toWeights = AsWeights(to);
			float[] result = new float[fromWeights.Count];
			for (int i = 0; i < result.Length; i++)
			{
				result[i] = float.Lerp(fromWeights[i], toWeights[i], amount);
			}
			return (T)(object)new ArraySegment<float>(result);
		}
	}

	/// <summary>
	/// Whether two values are exactly the same.
	/// </summary>
	public static bool AreEqual<T>(T left, T right) where T : struct
	{
		return typeof(T) == typeof(ArraySegment<float>)
			? AsWeights(left).AsSpan().SequenceEqual(AsWeights(right))
			: EqualityComparer<T>.Default.Equals(left, right);
	}

	/// <summary>
	/// Whether a value has neither infinities nor NaN in it.
	/// </summary>
	public static bool IsFinite<T>(T value) where T : struct
	{
		if (typeof(T) == typeof(Vector3))
		{
			Vector3 vector = (Vector3)(object)value;
			return float.IsFinite(vector.X) && float.IsFinite(vector.Y) && float.IsFinite(vector.Z);
		}
		else if (typeof(T) == typeof(Quaternion))
		{
			Quaternion rotation = (Quaternion)(object)value;
			return float.IsFinite(rotation.X) && float.IsFinite(rotation.Y) && float.IsFinite(rotation.Z) && float.IsFinite(rotation.W);
		}
		else
		{
			return AsWeights(value).All(float.IsFinite);
		}
	}

	/// <summary>
	/// The same value, written so that it is close to another one: a rotation has two quaternions, and this picks the nearer one.
	/// </summary>
	public static T AlignTo<T>(T value, T neighbor) where T : struct
	{
		if (typeof(T) == typeof(Quaternion))
		{
			Quaternion rotation = (Quaternion)(object)value;
			return Quaternion.Dot(rotation, (Quaternion)(object)neighbor) < 0 ? (T)(object)Quaternion.Negate(rotation) : value;
		}
		return value;
	}

	private static ArraySegment<float> AsWeights<T>(T value) where T : struct
	{
		return value is ArraySegment<float> weights ? weights : throw new NotSupportedException($"A track cannot hold values of the type {typeof(T)}.");
	}
}
