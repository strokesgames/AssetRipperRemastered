namespace AssetRipper.ShaderDecompiler.Compute;

/// <summary>
/// The kind of a <see cref="ComputeTextDeclaration"/>, which also decides the order of declarations in the output.
/// </summary>
internal enum ComputeTextDeclarationKind
{
	/// <summary>
	/// A struct type used by buffers or other declarations.
	/// </summary>
	StructType,
	/// <summary>
	/// A cbuffer.
	/// </summary>
	ConstantBuffer,
	/// <summary>
	/// A loose uniform, which HLSL puts into <c>$Globals</c>.
	/// </summary>
	Global,
	/// <summary>
	/// A texture, buffer or unordered access view.
	/// </summary>
	Resource,
	/// <summary>
	/// A sampler state.
	/// </summary>
	Sampler,
	/// <summary>
	/// A <c>static const</c> value. Never shared, because kernels can give the same name other values.
	/// </summary>
	Constant,
	/// <summary>
	/// A <c>groupshared</c> variable. Never shared, because kernels can give the same name other sizes.
	/// </summary>
	GroupShared,
	/// <summary>
	/// A helper function. Never shared, because it can read the kernel's own constants.
	/// </summary>
	Function,
}

/// <summary>
/// One HLSL declaration of a kernel translated to text.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Name">The declared name.</param>
/// <param name="Text">The declaration text, lines separated by <c>\n</c>.</param>
/// <param name="Identifiers">Every name the declaration introduces: the declared name, and the members of a cbuffer, whose
/// names are global in HLSL.</param>
internal sealed record class ComputeTextDeclaration(ComputeTextDeclarationKind Kind, string Name, string Text, IReadOnlyList<string> Identifiers)
{
	/// <summary>
	/// Whether the declaration can be written once for every kernel.
	/// </summary>
	public bool CanBeShared => Kind is not (ComputeTextDeclarationKind.Constant or ComputeTextDeclarationKind.GroupShared or ComputeTextDeclarationKind.Function);
}
