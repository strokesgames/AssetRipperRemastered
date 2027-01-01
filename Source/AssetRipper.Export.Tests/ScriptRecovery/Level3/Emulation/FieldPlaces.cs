namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Puts the fields of a generic type one behind the other, like the runtime does.
/// </summary>
internal static class FieldPlaces
{
	/// <summary>
	/// Finds the place of every field.
	/// </summary>
	/// <remarks>
	/// The fields of an object come first. A structure can have a static field of its own type, for example an empty value, and the size of
	/// that one is only known when the fields of an object have their places.
	/// </remarks>
	/// <param name="statics">For each field whether it is static, or null if it gets no place.</param>
	/// <param name="start">Where the first field of an object can be. The first static one is always at 0.</param>
	/// <param name="measure">Gives the size and the alignment of a field.</param>
	/// <param name="place">Gets the number of a field and its offset.</param>
	public static void Find(ReadOnlySpan<bool?> statics, int start, Func<int, (int Size, int Alignment)> measure, Action<int, int> place)
	{
		foreach (bool isStatic in (ReadOnlySpan<bool>)[false, true])
		{
			int end = isStatic ? 0 : start;
			for (int i = 0; i < statics.Length; i++)
			{
				if (statics[i] == isStatic)
				{
					(int size, int alignment) = measure.Invoke(i);
					int offset = end + alignment - 1 & -alignment;
					end = offset + Math.Max(size, 1);
					place.Invoke(i, offset);
				}
			}
		}
	}
}
