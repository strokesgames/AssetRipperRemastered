namespace AssetRipper.ShaderDecompiler.Usil;

/// <summary>
/// A declared texture, buffer or unordered access view.
/// </summary>
/// <param name="Register">The t# or u# register.</param>
/// <param name="Type">The resource type.</param>
/// <param name="ElementType">The HLSL element type, such as float4 or uint4.</param>
/// <param name="ElementKind">The component type of <paramref name="ElementType"/>.</param>
/// <param name="SampleCount">The sample count of a multisampled texture, 0 when not declared.</param>
/// <param name="Stride">The element size in bytes of a structured buffer, 0 otherwise.</param>
/// <param name="IsWritable">Whether this is an unordered access view.</param>
internal sealed record class UsilResource(int Register, UsilResourceType Type, string ElementType, UsilValueKind ElementKind, int SampleCount, int Stride, bool IsWritable)
{
	/// <summary>
	/// The number of address components a sample instruction passes, such as 2 for a 2D texture.
	/// </summary>
	public int SampleCoordinateCount => Type switch
	{
		UsilResourceType.Texture1D => 1,
		UsilResourceType.Texture1DArray or UsilResourceType.Texture2D or UsilResourceType.Texture2DMS => 2,
		UsilResourceType.TextureCubeArray => 4,
		_ => 3,
	};

	/// <summary>
	/// The number of address components a load passes, including the mip level where there is one.
	/// </summary>
	public int LoadCoordinateCount => Type switch
	{
		UsilResourceType.Buffer or UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer => 1,
		UsilResourceType.Texture1D or UsilResourceType.Texture2DMS => 2,
		UsilResourceType.Texture1DArray or UsilResourceType.Texture2D or UsilResourceType.Texture2DMSArray => 3,
		_ => 4,
	};

	/// <summary>
	/// The number of components of a texel offset or of a sampling gradient.
	/// </summary>
	public int OffsetCount => Type switch
	{
		UsilResourceType.Texture1D or UsilResourceType.Texture1DArray => 1,
		UsilResourceType.Texture3D or UsilResourceType.TextureCube or UsilResourceType.TextureCubeArray => 3,
		_ => 2,
	};

	/// <summary>
	/// The number of size components GetDimensions returns before the level count.
	/// </summary>
	public int SizeComponentCount => Type switch
	{
		UsilResourceType.Buffer or UsilResourceType.Texture1D or UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer => 1,
		UsilResourceType.Texture1DArray or UsilResourceType.Texture2D or UsilResourceType.TextureCube or UsilResourceType.Texture2DMS => 2,
		_ => 3,
	};

	/// <summary>
	/// Whether the resource is a multisampled texture.
	/// </summary>
	public bool IsMultisampled => Type is UsilResourceType.Texture2DMS or UsilResourceType.Texture2DMSArray;

	/// <summary>
	/// Whether the resource is a buffer rather than a texture.
	/// </summary>
	public bool IsBuffer => Type is UsilResourceType.Buffer or UsilResourceType.ByteAddressBuffer or UsilResourceType.StructuredBuffer;

	/// <summary>
	/// Whether the unordered access view is declared <c>globallycoherent</c>, so that its writes are visible across thread groups.
	/// </summary>
	public bool GloballyCoherent { get; init; }

	/// <summary>
	/// Whether the unordered access view is a rasterizer ordered view.
	/// </summary>
	public bool RasterizerOrdered { get; init; }

	/// <summary>
	/// Whether the structured view has a counter that the program increments or decrements itself (the declaration's
	/// order preserving counter flag), as <c>IncrementCounter</c> and <c>DecrementCounter</c> of a <c>RWStructuredBuffer</c> do.
	/// </summary>
	public bool HasCounter { get; init; }

	/// <summary>
	/// Whether the structured view is an append or consume buffer.
	/// </summary>
	public UsilCounterBufferKind CounterBufferKind { get; init; }

	/// <summary>
	/// Whether the dwords of a structured buffer's elements are declared as <c>int</c>, because signed atomic operations
	/// (InterlockedMax and InterlockedMin on int) target them; otherwise they are <c>uint</c>.
	/// </summary>
	public bool SignedElements { get; init; }

	/// <summary>
	/// What the program's uses of a typed unordered access view show about its component count, which decides the number of
	/// components of <see cref="ElementType"/>.
	/// </summary>
	public UsilViewComponents ComponentEvidence { get; init; }

	/// <summary>
	/// The HLSL type of the declaration, without the element type of structured buffers.
	/// </summary>
	public string GetHlslType()
	{
		string prefix = IsWritable ? RasterizerOrdered ? "RasterizerOrdered" : "RW" : string.Empty;
		if (GloballyCoherent)
		{
			prefix = $"globallycoherent {prefix}";
		}
		return Type switch
		{
			UsilResourceType.ByteAddressBuffer => $"{prefix}ByteAddressBuffer",
			UsilResourceType.StructuredBuffer when CounterBufferKind == UsilCounterBufferKind.Append => "AppendStructuredBuffer",
			UsilResourceType.StructuredBuffer when CounterBufferKind == UsilCounterBufferKind.Consume => "ConsumeStructuredBuffer",
			UsilResourceType.StructuredBuffer => $"{prefix}StructuredBuffer",
			UsilResourceType.Texture2DMS or UsilResourceType.Texture2DMSArray => SampleCount > 0 ? $"{Type}<{ElementType}, {SampleCount}>" : $"{Type}<{ElementType}>",
			_ when !IsWritable && Type is not UsilResourceType.Buffer && string.Equals(ElementType, "float4", StringComparison.Ordinal) => $"{Type}",
			_ => $"{prefix}{Type}<{ElementType}>",
		};
	}
}

/// <summary>
/// The HLSL object type of a resource. The names are the HLSL type names.
/// </summary>
internal enum UsilResourceType
{
	/// <summary>Texture1D.</summary>
	Texture1D,
	/// <summary>Texture1DArray.</summary>
	Texture1DArray,
	/// <summary>Texture2D.</summary>
	Texture2D,
	/// <summary>Texture2DArray.</summary>
	Texture2DArray,
	/// <summary>Texture2DMS.</summary>
	Texture2DMS,
	/// <summary>Texture2DMSArray.</summary>
	Texture2DMSArray,
	/// <summary>Texture3D.</summary>
	Texture3D,
	/// <summary>TextureCube.</summary>
	TextureCube,
	/// <summary>TextureCubeArray.</summary>
	TextureCubeArray,
	/// <summary>Buffer.</summary>
	Buffer,
	/// <summary>ByteAddressBuffer.</summary>
	ByteAddressBuffer,
	/// <summary>StructuredBuffer.</summary>
	StructuredBuffer,
}
