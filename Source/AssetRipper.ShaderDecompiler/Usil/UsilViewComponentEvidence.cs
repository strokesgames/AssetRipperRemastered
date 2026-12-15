namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// The kind of use that shows the number of components a typed unordered access view was declared with.
/// </summary>
/// <remarks>
/// DXBC declares every typed view with four return types, so only the uses tell <c>RWTexture2D&lt;float&gt;</c> from
/// <c>RWTexture2D&lt;float4&gt;</c>. The values are ordered: stronger evidence has a larger value. See <see cref="UsilViewComponents"/>.
/// </remarks>
internal enum UsilViewComponentEvidence
{
	/// <summary>
	/// The program does not use the view. It keeps four components.
	/// </summary>
	None,

	/// <summary>
	/// The program only stores constants whose components are all equal, such as the 0 of a clear. That compiles to the same
	/// store for any component count, so it is the weakest evidence of one component: views that only clears write are
	/// mostly one-component views (clears of <c>uint</c> textures and of indirect argument buffers).
	/// </summary>
	EqualConstants,

	/// <summary>
	/// The program only loads from the view. A load of the first component is taken as a one-component view, the common
	/// case; a load of another component shows more than one, but not how many, so the view keeps four.
	/// </summary>
	Loads,

	/// <summary>
	/// The program stores computed values or uses atomics. A store writes every lane and pads a value with fewer components
	/// than four by repeating its first one (<c>r0.xyxx</c> for two), so the lanes give the count; atomics need one component.
	/// </summary>
	Stores,
}
