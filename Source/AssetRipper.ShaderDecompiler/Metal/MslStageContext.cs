using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// How an MSL buffer parameter is declared in HLSL.
/// </summary>
internal enum MslBufferKind
{
	/// <summary>
	/// <c>VGlobals</c>, <c>FGlobals</c> or <c>_Globals</c>: the members become loose uniforms in <c>$Globals</c>.
	/// </summary>
	Globals,
	/// <summary>
	/// A named constant buffer passed by reference.
	/// </summary>
	ConstantBuffer,
	/// <summary>
	/// A constant buffer passed as a pointer to its struct elements, as instanced properties are.
	/// </summary>
	StructArray,
	/// <summary>
	/// A device buffer, declared as a structured buffer.
	/// </summary>
	StructuredBuffer,
	/// <summary>
	/// A device buffer of 32-bit words, declared as a byte address buffer.
	/// </summary>
	RawBuffer,
}

/// <summary>
/// A buffer parameter of the entry function.
/// </summary>
/// <param name="Name">The HLSL name: the cbuffer or structured buffer name.</param>
/// <param name="Kind">How the buffer is declared.</param>
/// <param name="StructName">The MSL struct of the buffer contents or elements.</param>
/// <param name="ArrayName">For a struct array, the name of the array inside the cbuffer.</param>
/// <param name="ArrayLength">For a struct array, the element count.</param>
/// <param name="IsWritable">For a structured or raw buffer, whether it is written.</param>
/// <param name="Element">For a structured buffer that SPIRV-Cross wraps in a struct, the element type; null when the elements are <paramref name="StructName"/>.</param>
/// <param name="Register">For a read-write buffer of a fragment program, the UAV register to declare, or -1 to let the compiler choose.</param>
internal sealed record class MslBufferBinding(string Name, MslBufferKind Kind, string StructName, string ArrayName, int ArrayLength, bool IsWritable, MslType? Element = null, int Register = -1);

/// <summary>
/// A sampler parameter or inline sampler of the entry function.
/// </summary>
internal sealed class MslSamplerBinding
{
	/// <summary>
	/// Creates a binding.
	/// </summary>
	public MslSamplerBinding(string name, bool isInline)
	{
		Name = name;
		IsInline = isInline;
	}

	/// <summary>
	/// The HLSL name.
	/// </summary>
	public string Name { get; }

	/// <summary>
	/// Whether this is a <c>constexpr</c> sampler, which Unity declares by name as an inline sampler state.
	/// </summary>
	public bool IsInline { get; }

	/// <summary>
	/// Whether the sampler is used for depth comparisons.
	/// </summary>
	public bool IsComparison { get; set; }

	/// <summary>
	/// Whether the sampler is used for ordinary sampling.
	/// </summary>
	public bool IsSampling { get; set; }
}

/// <summary>
/// A local variable visible to the translated code.
/// </summary>
/// <param name="Name">The HLSL name.</param>
/// <param name="Type">The type.</param>
internal sealed record class MslLocal(string Name, MslType Type);

/// <summary>
/// The program-wide state of translating one MSL entry function: declarations, resources, scopes and diagnostics.
/// </summary>
internal sealed partial class MslStageContext
{
	private static readonly HashSet<string> HlslReservedWords = new(StringComparer.Ordinal)
	{
		"in", "out", "inout", "uniform", "sample", "point", "line", "triangle", "lineadj", "triangleadj", "linear", "centroid",
		"nointerpolation", "noperspective", "precise", "shared", "groupshared", "vector", "matrix", "texture", "sampler", "string",
		"pass", "technique", "compile", "register", "packoffset", "row_major", "column_major", "snorm", "unorm", "extern", "cbuffer",
		"tbuffer", "discard", "asm", "half", "dword", "min16float", "min10float", "min16int", "min12int", "min16uint", "export",
		"interface", "class", "namespace", "typedef", "Texture", "Buffer", "globallycoherent", "SamplerState",
	};

	private readonly List<Dictionary<string, MslLocal>> scopes = [];
	private readonly HashSet<string> emittedStructs = new(StringComparer.Ordinal);
	private readonly List<MetalDeclaration> structDeclarations = [];
	private readonly List<MetalDeclaration> constantDeclarations = [];
	private readonly List<MetalDeclaration> functionDeclarations = [];
	private readonly HashSet<string> emittedConstants = new(StringComparer.Ordinal);

	/// <summary>
	/// Creates the context for <paramref name="program"/>.
	/// </summary>
	public MslStageContext(MslProgram program, ShaderType stage)
	{
		Program = program;
		Stage = stage;
		foreach (MslDeclaration declaration in program.Declarations)
		{
			switch (declaration)
			{
				case MslStructDeclaration structDeclaration:
					Structs[structDeclaration.Name] = structDeclaration;
					StructNames.Add(structDeclaration.Name);
					break;
				case MslTypeAliasDeclaration alias:
					AliasReferences[alias.Name] = alias.Type;
					break;
				case MslFunctionDeclaration function when function.Body is not null && function.StageQualifier.Length == 0:
					if (!Functions.TryGetValue(function.Name, out List<MslFunctionDeclaration>? overloads))
					{
						overloads = [];
						Functions.Add(function.Name, overloads);
					}
					overloads.Add(function);
					break;
			}
		}
		foreach ((string name, MslTypeReference reference) in AliasReferences)
		{
			Aliases[name] = MslTypeNames.Resolve(reference, StructNames, Aliases);
		}
		Helpers = new MslHelperFunctions(this);
	}

	/// <summary>
	/// The program.
	/// </summary>
	public MslProgram Program { get; }

	/// <summary>
	/// The stage of the entry function.
	/// </summary>
	public ShaderType Stage { get; }

	/// <summary>
	/// Whether the entry function is a vertex function.
	/// </summary>
	public bool IsVertex => Stage == ShaderType.Vertex;

	/// <summary>
	/// Whether the entry function is a compute kernel. Its <see cref="Stage"/> is <see cref="ShaderType.None"/>, since Unity's
	/// shader stages do not include compute.
	/// </summary>
	public bool IsKernel { get; set; }

	/// <summary>
	/// Whether the stage has implicit derivatives, which only fragment functions do.
	/// </summary>
	public bool HasDerivatives => Stage == ShaderType.Fragment;

	/// <summary>
	/// The structs by name.
	/// </summary>
	public Dictionary<string, MslStructDeclaration> Structs { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The struct names.
	/// </summary>
	public HashSet<string> StructNames { get; } = new(StringComparer.Ordinal);

	private Dictionary<string, MslTypeReference> AliasReferences { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Type aliases and the template parameter bindings of the function being translated.
	/// </summary>
	public Dictionary<string, MslType> Aliases { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The helper functions by name.
	/// </summary>
	public Dictionary<string, List<MslFunctionDeclaration>> Functions { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The translated helper functions.
	/// </summary>
	public MslHelperFunctions Helpers { get; }

	/// <summary>
	/// The values of function constants and foldable program-scope constants.
	/// </summary>
	public MslConstantFolder Constants { get; } = new();

	/// <summary>
	/// Program-scope variables that are not compile-time constants, such as immediate constant arrays.
	/// </summary>
	public Dictionary<string, MslDeclarationStatement> GlobalVariables { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The buffer parameters by MSL parameter name.
	/// </summary>
	public Dictionary<string, MslBufferBinding> Buffers { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The texture parameters by MSL name.
	/// </summary>
	public Dictionary<string, MslType> Textures { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The MSL name of the entry parameter that holds the stage input struct, or an empty string.
	/// </summary>
	public string StageInputName { get; set; } = string.Empty;

	/// <summary>
	/// The hidden counters of buffers, by the MSL name of the counter, with the HLSL name of the buffer they count.
	/// </summary>
	public Dictionary<string, string> Counters { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The UAV registers requested for the read-write textures of a fragment program, by MSL name.
	/// </summary>
	public Dictionary<string, int> UavRegisters { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The texture parameters whose samples are converted for a mobile program, see <see cref="Hlsl.NormalMapSamples"/>.
	/// </summary>
	public HashSet<string> NormalMapTextures { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The samplers by MSL name.
	/// </summary>
	public Dictionary<string, MslSamplerBinding> Samplers { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// MSL struct names replaced by other HLSL names, such as the stage input and output structs.
	/// </summary>
	public Dictionary<string, string> StructRenames { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The constructs that could not be translated.
	/// </summary>
	public List<string> Unsupported { get; } = [];

	/// <summary>
	/// Whether locals declared without a value start at zero. This is set when a branch on a function constant is removed:
	/// it may have written components that later code reads, and FXC rejects reading components that are never written.
	/// </summary>
	public bool InitializeLocals { get; set; }

	/// <summary>
	/// Whether the output needs Shader Model 5.
	/// </summary>
	public bool RequiresShaderModel5 { get; set; }

	/// <summary>
	/// Whether the output uses wave or quad intrinsics, which need Shader Model 6 and DXC.
	/// </summary>
	public bool RequiresWaveOperations { get; set; }

	/// <summary>
	/// Statements that must run before the statement being translated, such as an atomic operation whose result an expression
	/// reads (HLSL returns it through an out parameter); null where no statement can be placed, as in a loop condition.
	/// </summary>
	public List<string>? HoistedStatements { get; set; }

	/// <summary>
	/// How many operands that MSL evaluates only conditionally enclose the expression being translated: the branches of
	/// <c>?:</c> and the right operands of <c>&amp;&amp;</c> and <c>||</c>.
	/// </summary>
	/// <remarks>
	/// HLSL evaluates every operand of these operators, and an operation placed before the statement always runs, so an
	/// operation with side effects, such as an atomic, cannot be translated there.
	/// </remarks>
	public int ConditionalOperandDepth { get; set; }

	private int temporaryCount;

	/// <summary>
	/// A new local variable name that starts with <paramref name="prefix"/>, unique in the stage.
	/// </summary>
	public string CreateTemporaryName(string prefix)
	{
		string name = prefix + temporaryCount.ToString(CultureInfo.InvariantCulture);
		temporaryCount++;
		return name;
	}

	/// <summary>
	/// The deepest nesting of statements and expressions the translation follows. It counts across the helper functions that
	/// are translated on first use from inside other code, which the parser's own limit does not cover.
	/// </summary>
	public const int MaxNesting = 2 * MslParser.MaxDepth;

	private int nesting;

	/// <summary>
	/// Enters one level of statement or expression nesting; <see cref="LeaveNesting"/> leaves it.
	/// </summary>
	/// <exception cref="MetalProgramException">The code nests deeper than <see cref="MaxNesting"/> levels.</exception>
	public void EnterNesting()
	{
		nesting++;
		if (nesting > MaxNesting)
		{
			throw new MetalProgramException($"The code nests more than {MaxNesting} levels deep, counting the helper functions it calls.");
		}
	}

	/// <summary>
	/// Leaves one level of statement or expression nesting.
	/// </summary>
	public void LeaveNesting()
	{
		nesting--;
	}

	/// <summary>
	/// The struct, constant and helper function declarations requested so far, in dependency order.
	/// </summary>
	public IEnumerable<MetalDeclaration> CodeDeclarations => structDeclarations.Concat(constantDeclarations).Concat(functionDeclarations);

	/// <summary>
	/// Records a construct that could not be translated. Repeated reports are listed once.
	/// </summary>
	public void ReportUnsupported(string construct)
	{
		if (!Unsupported.Contains(construct, StringComparer.Ordinal))
		{
			Unsupported.Add(construct);
		}
	}

	/// <summary>
	/// Adds a translated helper function.
	/// </summary>
	public void AddFunction(MetalDeclaration declaration)
	{
		functionDeclarations.Add(declaration);
	}

	/// <summary>
	/// Opens a variable scope.
	/// </summary>
	public void PushScope()
	{
		scopes.Add(new Dictionary<string, MslLocal>(StringComparer.Ordinal));
	}

	/// <summary>
	/// Closes the innermost variable scope.
	/// </summary>
	public void PopScope()
	{
		scopes.RemoveAt(scopes.Count - 1);
	}

	/// <summary>
	/// Runs <paramref name="action"/> with a fresh set of scopes, as for a helper function body.
	/// </summary>
	public void WithIsolatedScopes(Action action)
	{
		List<Dictionary<string, MslLocal>> saved = [.. scopes];
		scopes.Clear();
		try
		{
			action();
		}
		finally
		{
			scopes.Clear();
			scopes.AddRange(saved);
		}
	}

	/// <summary>
	/// Declares a local variable and returns its HLSL name, which differs from the MSL name when that is reserved in HLSL.
	/// </summary>
	public string DeclareLocal(string name, MslType type)
	{
		string hlslName = GetSafeName(name);
		scopes[^1][name] = new MslLocal(hlslName, type);
		return hlslName;
	}

	/// <summary>
	/// Finds a local variable.
	/// </summary>
	public bool TryGetLocal(string name, [NotNullWhen(true)] out MslLocal? local)
	{
		for (int i = scopes.Count - 1; i >= 0; i--)
		{
			if (scopes[i].TryGetValue(name, out local))
			{
				return true;
			}
		}
		local = null;
		return false;
	}

	/// <summary>
	/// A name that is not reserved in HLSL.
	/// </summary>
	public static string GetSafeName(string name)
	{
		return HlslReservedWords.Contains(name) ? name + "_" : name;
	}

	/// <summary>
	/// Resolves a written type.
	/// </summary>
	public MslType ResolveType(MslTypeReference reference)
	{
		return MslTypeNames.Resolve(reference, StructNames, Aliases);
	}

	/// <summary>
	/// The HLSL name of <paramref name="type"/>; a struct is renamed or declared on first use.
	/// </summary>
	public string GetHlslTypeName(MslType type)
	{
		switch (type.Kind)
		{
			case MslTypeKind.Struct:
				if (StructRenames.TryGetValue(type.Name, out string? renamed))
				{
					return renamed;
				}
				RequestStruct(type.Name);
				return type.Name;
			case MslTypeKind.Unknown:
			case MslTypeKind.Array:
			case MslTypeKind.Texture:
			case MslTypeKind.Sampler:
				ReportUnsupported($"type {type}");
				return "float4";
			default:
				return type.GetHlslName();
		}
	}

	/// <summary>
	/// Finds the declaration of member <paramref name="member"/> of struct <paramref name="structName"/>.
	/// </summary>
	public bool TryGetMember(string structName, string member, [NotNullWhen(true)] out MslTypeReference? type, [NotNullWhen(true)] out MslDeclarator? declarator)
	{
		if (Structs.TryGetValue(structName, out MslStructDeclaration? structDeclaration))
		{
			foreach (MslDeclarationStatement statement in structDeclaration.Members)
			{
				foreach (MslDeclarator candidate in statement.Declarators)
				{
					if (string.Equals(candidate.Name, member, StringComparison.Ordinal))
					{
						type = statement.Type;
						declarator = candidate;
						return true;
					}
				}
			}
		}
		type = null;
		declarator = null;
		return false;
	}

	/// <summary>
	/// The type of a declared variable or member, with its array dimensions.
	/// </summary>
	public MslType GetDeclaredType(MslTypeReference reference, MslDeclarator declarator)
	{
		MslType type = ResolveType(reference);
		for (int i = declarator.ArrayDimensions.Count - 1; i >= 0; i--)
		{
			MslConstant? length = declarator.ArrayDimensions[i] is { } dimension ? Constants.TryEvaluate(dimension) : null;
			type = MslType.CreateArray(type, length is { } value ? (int)value.Integer : 0);
		}
		return type;
	}

	/// <summary>
	/// Splits an HLSLcc matrix member name such as <c>hlslcc_mtx4x4unity_ObjectToWorld</c> into the matrix name.
	/// </summary>
	public static bool TryGetSplitMatrixName(string member, [NotNullWhen(true)] out string? name)
	{
		Match match = SplitMatrixName().Match(member);
		name = match.Success ? match.Groups[1].Value : null;
		return match.Success;
	}

	/// <summary>
	/// The HLSL member declarations of a struct, with HLSLcc's split matrices joined back into matrices.
	/// </summary>
	public List<string> GetMemberDeclarations(string structName)
	{
		List<string> lines = [];
		if (!Structs.TryGetValue(structName, out MslStructDeclaration? structDeclaration))
		{
			ReportUnsupported($"struct {structName}");
			return lines;
		}
		foreach (MslDeclarationStatement statement in structDeclaration.Members)
		{
			foreach (MslDeclarator declarator in statement.Declarators)
			{
				lines.Add(DeclareMember(statement.Type, declarator));
			}
		}
		return lines;
	}

	private string DeclareMember(MslTypeReference reference, MslDeclarator declarator)
	{
		MslType type = GetDeclaredType(reference, declarator);
		if (TryGetSplitMatrixName(declarator.Name, out string? matrixName) && type.Kind == MslTypeKind.Array && type.Element is { Kind: MslTypeKind.Vector } column)
		{
			int columns = column.Columns;
			int matrices = type.ArrayLength / columns;
			string matrixType = MslType.CreateMatrix(column.Scalar, columns, columns).GetHlslName();
			return matrices <= 1 ? $"{matrixType} {matrixName};" : $"{matrixType} {matrixName}[{matrices.ToString(CultureInfo.InvariantCulture)}];";
		}

		MslType element = type;
		string dimensions = string.Empty;
		while (element.Kind == MslTypeKind.Array && element.Element is not null)
		{
			dimensions += $"[{element.ArrayLength.ToString(CultureInfo.InvariantCulture)}]";
			element = element.Element;
		}
		return $"{GetHlslTypeName(element)} {GetSafeName(declarator.Name)}{dimensions};";
	}

	/// <summary>
	/// The name of the point sampler with clamped addressing that reads single texels.
	/// </summary>
	public const string PointSamplerName = "sampler_PointClamp";

	/// <summary>
	/// Declares the inline point sampler <see cref="PointSamplerName"/>, which Unity creates from its name, and returns its name.
	/// </summary>
	public string RequestPointSampler()
	{
		if (!Samplers.TryGetValue(PointSamplerName, out MslSamplerBinding? binding))
		{
			binding = new MslSamplerBinding(PointSamplerName, true);
			Samplers[PointSamplerName] = binding;
		}
		binding.IsSampling = true;
		return PointSamplerName;
	}

	/// <summary>
	/// Declares a struct used by the translated code, unless it was declared already.
	/// </summary>
	public void RequestStruct(string name)
	{
		if (!emittedStructs.Add(name))
		{
			return;
		}
		List<string> members = GetMemberDeclarations(name);
		List<string> lines = [$"struct {name}", "{"];
		lines.AddRange(members.Select(m => "\t" + m));
		lines.Add("};");
		structDeclarations.Add(new MetalDeclaration(MetalDeclarationKind.Struct, name, lines));
	}

	/// <summary>
	/// Declares a <c>groupshared</c> variable for a <c>threadgroup</c> variable of a kernel, which HLSL declares at program scope.
	/// </summary>
	/// <param name="name">The HLSL name.</param>
	/// <param name="line">The declaration.</param>
	public void DeclareGroupShared(string name, string line)
	{
		if (emittedConstants.Add("groupshared:" + name))
		{
			constantDeclarations.Add(new MetalDeclaration(MetalDeclarationKind.GroupShared, name, [line]));
		}
	}

	/// <summary>
	/// Declares a program-scope constant used by the translated code, unless it was declared already.
	/// </summary>
	/// <param name="name">The MSL name.</param>
	/// <param name="lines">Produces the declaration lines.</param>
	public void RequestConstant(string name, Func<List<string>> lines)
	{
		if (emittedConstants.Add(name))
		{
			constantDeclarations.Add(new MetalDeclaration(MetalDeclarationKind.Constant, name, lines()));
		}
	}

	[GeneratedRegex(@"^hlslcc_mtx\dx\d(\w+)$")]
	private static partial Regex SplitMatrixName();
}
