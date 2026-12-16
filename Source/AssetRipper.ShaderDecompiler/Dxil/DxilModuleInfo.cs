using AssetRipper.ShaderDecompiler.Dxil.Llvm;

namespace AssetRipper.ShaderDecompiler.Dxil;

/// <summary>
/// The DXIL metadata of a module: the entry function, its signatures and its resource bindings.
/// </summary>
/// <remarks>
/// The layout follows DxilMDHelper in DXC. <c>dx.entryPoints</c> holds one tuple per entry:
/// (function, name, signatures, resources, properties). The signatures are (inputs, outputs, patch constants), and the
/// resources are (SRVs, UAVs, CBVs, samplers). Resource and element names may be stripped, but the class, range id,
/// register and kind always remain, and those are what the program refers to.
/// </remarks>
internal sealed class DxilModuleInfo
{
	private DxilModuleInfo(LlvmFunction entry, string entryName)
	{
		EntryFunction = entry;
		EntryName = entryName;
	}

	/// <summary>
	/// The entry function.
	/// </summary>
	public LlvmFunction EntryFunction { get; }

	/// <summary>
	/// The entry point name.
	/// </summary>
	public string EntryName { get; }

	/// <summary>
	/// The shader model profile prefix, such as ps or vs.
	/// </summary>
	public string ShaderModelKind { get; private set; } = string.Empty;

	/// <summary>
	/// The input signature elements by id.
	/// </summary>
	public List<DxilSignatureElement> Inputs { get; } = [];

	/// <summary>
	/// The output signature elements by id.
	/// </summary>
	public List<DxilSignatureElement> Outputs { get; } = [];

	/// <summary>
	/// The patch constant signature elements by id: the outputs of a hull shader's patch constant function, the patch
	/// constant inputs of a domain shader.
	/// </summary>
	public List<DxilSignatureElement> PatchConstants { get; } = [];

	/// <summary>
	/// The stage properties of the entry point.
	/// </summary>
	public DxilStageProperties StageProperties { get; private set; } = new();

	/// <summary>
	/// The resources of every class.
	/// </summary>
	public List<DxilResource> Resources { get; } = [];

	/// <summary>
	/// The resource of <paramref name="resourceClass"/> with range id <paramref name="id"/>, or null.
	/// </summary>
	public DxilResource? FindResource(DxilResourceClass resourceClass, long id)
	{
		return Resources.FirstOrDefault(r => r.Class == resourceClass && r.Id == id);
	}

	/// <summary>
	/// Reads the metadata of <paramref name="module"/>.
	/// </summary>
	/// <exception cref="DxilException">The module has no entry point.</exception>
	public static DxilModuleInfo Read(LlvmModule module)
	{
		LlvmMetadataNode entry = module.GetNamedMetadata("dx.entryPoints").OfType<LlvmMetadataNode>().FirstOrDefault()
			?? throw new DxilException("The module has no dx.entryPoints metadata.");
		LlvmFunction function = entry.Get(0) is LlvmMetadataValue { Value: LlvmFunction entryFunction }
			? entryFunction
			: module.Functions.FirstOrDefault(f => !f.IsDeclaration) ?? throw new DxilException("The module has no entry function.");
		if (function.IsDeclaration)
		{
			throw new DxilException("The entry function has no body.");
		}

		DxilModuleInfo info = new(function, entry.GetString(1));
		if (module.GetNamedMetadata("dx.shaderModel").FirstOrDefault() is LlvmMetadataNode shaderModel)
		{
			info.ShaderModelKind = shaderModel.GetString(0);
		}
		if (entry.GetNode(2) is { } signatures)
		{
			ReadSignature(signatures.GetNode(0), info.Inputs);
			ReadSignature(signatures.GetNode(1), info.Outputs);
			ReadSignature(signatures.GetNode(2), info.PatchConstants);
		}
		info.StageProperties = DxilStageProperties.Read(entry.GetNode(4));
		LlvmMetadataNode? resources = entry.GetNode(3) ?? module.GetNamedMetadata("dx.resources").FirstOrDefault() as LlvmMetadataNode;
		if (resources is not null)
		{
			ReadResources(resources.GetNode(0), DxilResourceClass.ShaderResource, info.Resources);
			ReadResources(resources.GetNode(1), DxilResourceClass.UnorderedAccess, info.Resources);
			ReadResources(resources.GetNode(2), DxilResourceClass.ConstantBuffer, info.Resources);
			ReadResources(resources.GetNode(3), DxilResourceClass.Sampler, info.Resources);
		}
		return info;
	}

	/// <summary>
	/// Reads the <c>dx.resources</c> list of <paramref name="module"/> without its entry point, for modules whose functions
	/// have no bodies, such as the reflection module DXC writes to the STAT part.
	/// </summary>
	internal static List<DxilResource> ReadResourceList(LlvmModule module)
	{
		List<DxilResource> resources = [];
		if (module.GetNamedMetadata("dx.resources").FirstOrDefault() is LlvmMetadataNode list)
		{
			ReadResources(list.GetNode(0), DxilResourceClass.ShaderResource, resources);
			ReadResources(list.GetNode(1), DxilResourceClass.UnorderedAccess, resources);
			ReadResources(list.GetNode(2), DxilResourceClass.ConstantBuffer, resources);
			ReadResources(list.GetNode(3), DxilResourceClass.Sampler, resources);
		}
		return resources;
	}

	private static void ReadSignature(LlvmMetadataNode? list, List<DxilSignatureElement> elements)
	{
		if (list is null)
		{
			return;
		}
		foreach (LlvmMetadata? item in list.Operands)
		{
			if (item is not LlvmMetadataNode node)
			{
				continue;
			}
			// (id, name, component type, semantic kind, semantic indices, interpolation, rows, columns, start row, start column, properties)
			List<int> indices = [];
			if (node.GetNode(4) is { } indexList)
			{
				for (int i = 0; i < indexList.Operands.Length; i++)
				{
					indices.Add((int)indexList.GetInteger(i));
				}
			}
			elements.Add(new DxilSignatureElement(
				(int)node.GetInteger(0),
				node.GetString(1),
				(DxilComponentType)node.GetInteger(2),
				(DxilSemanticKind)node.GetInteger(3),
				indices,
				(DxilInterpolationMode)node.GetInteger(5),
				(int)node.GetInteger(6, 1),
				(int)node.GetInteger(7, 1),
				(int)node.GetInteger(8, -1),
				(int)node.GetInteger(9, -1)));
		}
	}

	private static void ReadResources(LlvmMetadataNode? list, DxilResourceClass resourceClass, List<DxilResource> resources)
	{
		if (list is null)
		{
			return;
		}
		foreach (LlvmMetadata? item in list.Operands)
		{
			if (item is not LlvmMetadataNode node)
			{
				continue;
			}
			// Common part: (id, global symbol, name, space, lower bound, range size), then per class.
			DxilResource resource = new(resourceClass, node.GetInteger(0), (int)node.GetInteger(3), (int)node.GetInteger(4), node.GetInteger(5, 1));
			resource.Name = node.GetString(2);
			if (node.Get(1) is LlvmMetadataValue { Value: { } symbol } && symbol.Type.ElementType is { } symbolType)
			{
				resource.TypeName = symbolType.Name;
			}
			LlvmMetadataNode? extra = null;
			switch (resourceClass)
			{
				case DxilResourceClass.ShaderResource:
					resource.Kind = (DxilResourceKind)node.GetInteger(6);
					resource.SampleCount = (int)node.GetInteger(7);
					extra = node.GetNode(8);
					break;
				case DxilResourceClass.UnorderedAccess:
					resource.Kind = (DxilResourceKind)node.GetInteger(6);
					extra = node.GetNode(10);
					break;
				case DxilResourceClass.ConstantBuffer:
					resource.Kind = DxilResourceKind.ConstantBuffer;
					resource.SizeInBytes = (int)node.GetInteger(6);
					break;
				case DxilResourceClass.Sampler:
					resource.Kind = DxilResourceKind.Sampler;
					resource.IsComparisonSampler = node.GetInteger(6) == 1;
					break;
			}
			if (extra is not null)
			{
				// Tag/value pairs: 0 = element component type of typed resources, 1 = structured buffer stride.
				for (int i = 0; i + 1 < extra.Operands.Length; i += 2)
				{
					switch (extra.GetInteger(i))
					{
						case 0:
							resource.ElementType = (DxilComponentType)extra.GetInteger(i + 1);
							break;
						case 1:
							resource.Stride = (int)extra.GetInteger(i + 1);
							break;
					}
				}
			}
			resources.Add(resource);
		}
	}
}

/// <summary>
/// One element of a DXIL signature.
/// </summary>
/// <param name="Id">The element id that loadInput and storeOutput use.</param>
/// <param name="SemanticName">The semantic name, such as TEXCOORD or SV_Position.</param>
/// <param name="ComponentType">The component type.</param>
/// <param name="SemanticKind">The system value kind, or arbitrary.</param>
/// <param name="SemanticIndices">The semantic index of each row.</param>
/// <param name="Interpolation">The interpolation mode.</param>
/// <param name="Rows">The number of rows.</param>
/// <param name="Columns">The number of columns.</param>
/// <param name="StartRow">The first register, or -1 when the element is not packed into registers.</param>
/// <param name="StartColumn">The first component, or -1.</param>
internal sealed record class DxilSignatureElement(
	int Id,
	string SemanticName,
	DxilComponentType ComponentType,
	DxilSemanticKind SemanticKind,
	IReadOnlyList<int> SemanticIndices,
	DxilInterpolationMode Interpolation,
	int Rows,
	int Columns,
	int StartRow,
	int StartColumn);

/// <summary>
/// One resource range of a DXIL module.
/// </summary>
internal sealed class DxilResource
{
	/// <summary>
	/// Creates a resource.
	/// </summary>
	public DxilResource(DxilResourceClass resourceClass, long id, int space, int lowerBound, long rangeSize)
	{
		Class = resourceClass;
		Id = id;
		Space = space;
		LowerBound = lowerBound;
		RangeSize = rangeSize;
	}

	/// <summary>
	/// The resource class.
	/// </summary>
	public DxilResourceClass Class { get; }

	/// <summary>
	/// The range id within the class, as createHandle refers to it.
	/// </summary>
	public long Id { get; }

	/// <summary>
	/// The register space.
	/// </summary>
	public int Space { get; }

	/// <summary>
	/// The first register.
	/// </summary>
	public int LowerBound { get; }

	/// <summary>
	/// The number of registers, or -1 for an unbounded range.
	/// </summary>
	public long RangeSize { get; }

	/// <summary>
	/// The name, empty when reflection was stripped.
	/// </summary>
	public string Name { get; set; } = string.Empty;

	/// <summary>
	/// The name of the HLSL type of the resource, such as hostlayout.$Globals or class.Texture2D&lt;vector&lt;float, 4&gt; &gt;.
	/// </summary>
	public string TypeName { get; set; } = string.Empty;

	/// <summary>
	/// The shape of the resource.
	/// </summary>
	public DxilResourceKind Kind { get; set; }

	/// <summary>
	/// The sample count of a multisampled texture.
	/// </summary>
	public int SampleCount { get; set; }

	/// <summary>
	/// The element component type of a typed resource.
	/// </summary>
	public DxilComponentType ElementType { get; set; } = DxilComponentType.F32;

	/// <summary>
	/// The element stride of a structured buffer.
	/// </summary>
	public int Stride { get; set; }

	/// <summary>
	/// The size of a constant buffer in bytes.
	/// </summary>
	public int SizeInBytes { get; set; }

	/// <summary>
	/// Whether a sampler is a comparison sampler.
	/// </summary>
	public bool IsComparisonSampler { get; set; }
}

/// <summary>
/// The DXIL resource classes, in the order createHandle numbers them.
/// </summary>
internal enum DxilResourceClass
{
	ShaderResource = 0,
	UnorderedAccess = 1,
	ConstantBuffer = 2,
	Sampler = 3,
}

/// <summary>
/// The DXIL resource shapes.
/// </summary>
internal enum DxilResourceKind
{
	Invalid = 0,
	Texture1D = 1,
	Texture2D = 2,
	Texture2DMS = 3,
	Texture3D = 4,
	TextureCube = 5,
	Texture1DArray = 6,
	Texture2DArray = 7,
	Texture2DMSArray = 8,
	TextureCubeArray = 9,
	TypedBuffer = 10,
	RawBuffer = 11,
	StructuredBuffer = 12,
	ConstantBuffer = 13,
	Sampler = 14,
	TextureBuffer = 15,
	RayTracingAccelerationStructure = 16,
	FeedbackTexture2D = 17,
	FeedbackTexture2DArray = 18,
}

/// <summary>
/// The DXIL component types.
/// </summary>
internal enum DxilComponentType
{
	Invalid = 0,
	I1 = 1,
	I16 = 2,
	U16 = 3,
	I32 = 4,
	U32 = 5,
	I64 = 6,
	U64 = 7,
	F16 = 8,
	F32 = 9,
	F64 = 10,
	SNormF16 = 11,
	UNormF16 = 12,
	SNormF32 = 13,
	UNormF32 = 14,
	SNormF64 = 15,
	UNormF64 = 16,
	PackedS8x32 = 17,
	PackedU8x32 = 18,
}

/// <summary>
/// The DXIL semantic kinds (system values).
/// </summary>
internal enum DxilSemanticKind
{
	Arbitrary = 0,
	VertexID = 1,
	InstanceID = 2,
	Position = 3,
	RenderTargetArrayIndex = 4,
	ViewPortArrayIndex = 5,
	ClipDistance = 6,
	CullDistance = 7,
	OutputControlPointID = 8,
	DomainLocation = 9,
	PrimitiveID = 10,
	GSInstanceID = 11,
	SampleIndex = 12,
	IsFrontFace = 13,
	Coverage = 14,
	InnerCoverage = 15,
	Target = 16,
	Depth = 17,
	DepthLessEqual = 18,
	DepthGreaterEqual = 19,
	StencilRef = 20,
	DispatchThreadID = 21,
	GroupID = 22,
	GroupIndex = 23,
	GroupThreadID = 24,
	TessFactor = 25,
	InsideTessFactor = 26,
	ViewID = 27,
	Barycentrics = 28,
	ShadingRate = 29,
	CullPrimitive = 30,
}

/// <summary>
/// The DXIL interpolation modes.
/// </summary>
internal enum DxilInterpolationMode
{
	Undefined = 0,
	Constant = 1,
	Linear = 2,
	LinearCentroid = 3,
	LinearNoPerspective = 4,
	LinearNoPerspectiveCentroid = 5,
	LinearSample = 6,
	LinearNoPerspectiveSample = 7,
}
