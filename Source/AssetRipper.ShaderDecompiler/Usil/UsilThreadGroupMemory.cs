namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// A thread group shared memory declaration (DXBC <c>dcl_tgsm_raw</c> or <c>dcl_tgsm_structured</c>), written as a
/// <c>groupshared</c> array.
/// </summary>
/// <param name="Register">The g# register.</param>
/// <param name="Stride">The element size in bytes; 4 for raw memory.</param>
/// <param name="Count">The number of elements.</param>
/// <param name="IsRaw">Whether the memory is addressed by byte (raw) rather than by element and offset (structured).</param>
internal sealed record class UsilThreadGroupMemory(int Register, int Stride, int Count, bool IsRaw)
{
	/// <summary>
	/// The prefix of the variable names of thread group memory.
	/// </summary>
	public const string NamePrefix = "groupShared";

	/// <summary>
	/// Whether signed atomic operations target the memory, so that its dwords are declared as <c>int</c>.
	/// </summary>
	public bool SignedElements { get; init; }

	/// <summary>
	/// The number of dwords of one element.
	/// </summary>
	public int DwordsPerElement => Math.Max(Stride / 4, 1);

	/// <summary>
	/// Whether structured elements are single dwords, so that the array holds dwords instead of element structs.
	/// </summary>
	public bool IsDwordArray => !IsRaw && DwordsPerElement == 1;

	/// <summary>
	/// Whether raw memory is a single dword, declared as a plain <c>uint</c> variable.
	/// </summary>
	/// <remarks>
	/// The compiler makes raw memory of a groupshared variable that is not an array, such as a counter; a struct of dwords
	/// gives larger raw memory. An array is always structured.
	/// </remarks>
	public bool IsSingleDword => IsRaw && Count == 1;

	/// <summary>
	/// The variable name of thread group memory register <paramref name="register"/>.
	/// </summary>
	public static string GetName(int register)
	{
		return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{NamePrefix}{register}");
	}
}
