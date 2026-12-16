using System.Globalization;
using System.Text;

namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// Translates one parsed GLSL stage to HLSL pieces: resource declarations, helper functions and the entry point body.
/// </summary>
/// <remarks>
/// <para>
/// Construction collects the declarations; <see cref="Translate"/> then writes the code once the program has decided how the stage's
/// inputs and outputs are named. Each instance translates once.
/// </para>
/// <para>
/// Uniform blocks become constant buffers with the block name, which is the original constant buffer name. HLSLcc renames members a
/// stage does not use to <c>Xhlslcc_UnusedX&lt;name&gt;</c> but keeps them for the layout; the output restores the names, so both stages
/// declare the same buffer. The <c>_Globals</c> block of programs compiled through SPIR-V holds what Unity puts in $Globals, so its
/// used members become loose uniforms. GLSL globals without a storage qualifier (HLSLcc's <c>u_xlat</c> registers) become locals of the
/// entry point, or static globals when helper functions use them.
/// </para>
/// </remarks>
internal sealed partial class GlslStageTranslator
{
	/// <summary>
	/// The prefix HLSLcc gives uniform block members the stage does not use.
	/// </summary>
	public const string UnusedPrefix = "Xhlslcc_UnusedX";

	private readonly GlslTranslationUnit unit;
	private readonly GlesTranslationContext context;
	private readonly GlslExpressionTranslator expressions;
	private readonly IReadOnlyDictionary<string, string> functionRenames;
	private readonly IReadOnlyCollection<string> bufferNames;
	private readonly List<GlesInterfaceVariable> inputs = [];
	private readonly List<GlesInterfaceVariable> outputs = [];
	private readonly List<GlslVariableDeclaration> temporaries = [];
	private readonly List<HlslDeclaration> declarations = [];
	private readonly Dictionary<string, string> textureTypes = new(StringComparer.Ordinal);
	private readonly List<GlslFunctionDefinition> functions = [];
	private readonly HashSet<string> identifiers = new(StringComparer.Ordinal);
	private HashSet<string>? written;

	/// <summary>
	/// Collects the declarations of <paramref name="unit"/>.
	/// </summary>
	/// <param name="stage">The stage.</param>
	/// <param name="unit">The parsed stage.</param>
	/// <param name="functionRenames">HLSL names for functions whose GLSL name the other stage defines differently.</param>
	/// <exception cref="GlslTranslationException">A declaration has no HLSL translation.</exception>
	/// <param name="options">What Unity's metadata tells about the program, or null for nothing.</param>
	public GlslStageTranslator(GlesShaderStage stage, GlslTranslationUnit unit, IReadOnlyDictionary<string, string>? functionRenames = null, GlesTranslationOptions? options = null)
	{
		this.unit = unit;
		bufferNames = (options ?? GlesTranslationOptions.None).BufferNames;
		this.functionRenames = functionRenames ?? new Dictionary<string, string>(StringComparer.Ordinal);
		context = new GlesTranslationContext(stage);
		context.NormalMapTextures.UnionWith((options ?? GlesTranslationOptions.None).NormalMapTextures);
		context.MobileNormalMaps = (options ?? GlesTranslationOptions.None).MobileNormalMaps;
		expressions = new GlslExpressionTranslator(context);
		Collect();
	}

	/// <summary>
	/// The stage inputs: vertex attributes or interpolated fragment inputs.
	/// </summary>
	public IReadOnlyList<GlesInterfaceVariable> Inputs => inputs;

	/// <summary>
	/// The stage outputs: interpolated vertex outputs or fragment outputs.
	/// </summary>
	public IReadOnlyList<GlesInterfaceVariable> Outputs => outputs;

	/// <summary>
	/// Whether the stage has a main function.
	/// </summary>
	public bool HasMain => functions.Any(f => f.Name == "main" && f.Body is not null);

	/// <summary>
	/// Whether the stage's code references <paramref name="name"/>.
	/// </summary>
	public bool References(string name)
	{
		return identifiers.Contains(name);
	}

	/// <summary>
	/// Whether the stage's code may write the global <paramref name="name"/>, see <see cref="GlslWriteCollector"/>.
	/// </summary>
	public bool Writes(string name)
	{
		if (written is null)
		{
			written = new HashSet<string>(StringComparer.Ordinal);
			HashSet<string> userFunctions = new(functions.Where(f => f.Name != "main").Select(f => f.Name), StringComparer.Ordinal);
			foreach (GlslFunctionDefinition function in functions)
			{
				GlslWriteCollector.Collect(function.Body, userFunctions, written);
			}
		}
		return written.Contains(name);
	}

	private void Collect()
	{
		foreach (GlslExternalDeclaration declaration in unit.Declarations)
		{
			switch (declaration)
			{
				case GlslStructDefinition structDefinition:
					RegisterStruct(structDefinition);
					break;
				case GlslBlockDefinition block:
					RegisterBlock(block);
					break;
				case GlslVariableDeclaration variable:
					RegisterGlobal(variable);
					GlslIdentifierCollector.Collect(variable, identifiers);
					break;
				case GlslFunctionDefinition function:
					RegisterFunction(function);
					GlslIdentifierCollector.Collect(function.Body, identifiers);
					break;
				case GlslQualifierDeclaration qualifiers:
					if (qualifiers.Qualifiers.GetLayout("num_views") is { } views && int.TryParse(views, NumberStyles.None, CultureInfo.InvariantCulture, out int count))
					{
						context.MultiviewViews = count;
					}
					if (qualifiers.Qualifiers.HasLayout("early_fragment_tests") && context.Stage == GlesShaderStage.Fragment)
					{
						// [earlydepthstencil] needs Shader Model 5.
						context.EarlyFragmentTests = true;
						context.NeedsShaderModel5 = true;
					}
					if (context.Stage == GlesShaderStage.Compute && qualifiers.Qualifiers.HasLayout("local_size_x"))
					{
						context.LocalSize = [GetLocalSize(qualifiers.Qualifiers, "local_size_x"), GetLocalSize(qualifiers.Qualifiers, "local_size_y"), GetLocalSize(qualifiers.Qualifiers, "local_size_z")];
					}
					break;
			}
		}
	}

	private void RegisterStruct(GlslStructDefinition definition)
	{
		List<GlslSymbol> members = [];
		StringBuilder text = new();
		text.Append("struct ").Append(definition.Name).Append("\n{\n");
		foreach (GlslVariableDeclaration member in definition.Members)
		{
			foreach (GlslDeclarator declarator in member.Declarators)
			{
				(GlslSymbol symbol, string line) = TranslateUniformMember(member, declarator, false);
				members.Add(symbol);
				text.Append('\t').Append(line).Append('\n');
			}
		}
		text.Append("};");
		context.Structs[definition.Name] = new GlslStructInfo(definition.Name, members);
		declarations.Add(new HlslDeclaration(HlslDeclarationKind.StructType, definition.Name, text.ToString(), [definition.Name]));
	}

	private void RegisterBlock(GlslBlockDefinition block)
	{
		if (block.Qualifiers.Storage == "buffer")
		{
			RegisterStorageBuffer(block);
			return;
		}
		if (block.Qualifiers.Storage != "uniform")
		{
			throw new GlslTranslationException($"{block.Qualifiers.Storage} blocks are not supported ({block.BlockName}).");
		}
		if (block.IsInstanceArray)
		{
			throw new GlslTranslationException($"Arrays of uniform blocks are not supported ({block.BlockName}).");
		}
		bool rowMajor = block.Qualifiers.HasLayout("row_major");
		string bufferName = ResolveBufferName(block.BlockName);
		// Unity names a compute kernel's part of $Globals CGlobals.
		bool loose = bufferName is "_Globals" or "$Globals" or "Globals" or "type_Globals" || context.Stage == GlesShaderStage.Compute && bufferName == "CGlobals";
		List<GlslSymbol> members = [];
		List<string> lines = [];
		List<string> names = [bufferName];
		foreach (GlslVariableDeclaration member in block.Members)
		{
			foreach (GlslDeclarator declarator in member.Declarators)
			{
				(GlslSymbol symbol, string line) = TranslateUniformMember(member, declarator, rowMajor);
				members.Add(symbol);
				string memberName = symbol.MatrixColumns?.HlslName ?? symbol.Hlsl;
				if (loose)
				{
					if (!declarator.Name.StartsWith(UnusedPrefix, StringComparison.Ordinal))
					{
						declarations.Add(new HlslDeclaration(HlslDeclarationKind.Global, memberName, line, [memberName]));
					}
				}
				else
				{
					lines.Add(line);
					names.Add(memberName);
				}
				if (block.InstanceName is null)
				{
					context.Globals[declarator.Name] = symbol;
				}
			}
		}
		if (!loose)
		{
			string text = $"cbuffer {bufferName}\n{{\n{string.Concat(lines.Select(l => $"\t{l}\n"))}}};";
			declarations.Add(new HlslDeclaration(HlslDeclarationKind.ConstantBuffer, bufferName, text, names));
		}
		if (block.InstanceName is not null)
		{
			// Constant buffers have no instance in HLSL: member access on the instance becomes a plain name.
			context.Structs[block.BlockName] = new GlslStructInfo(block.BlockName, members);
			context.Globals[block.InstanceName] = new GlslSymbol(block.InstanceName, GlslType.Struct(block.BlockName), string.Empty, HlslPrecedence.Primary);
		}
	}

	/// <summary>
	/// The constant buffer name for a uniform block: the block name, or the name Unity's metadata records when the block name only
	/// adds the <c>type_</c> prefix of SPIR-V tools.
	/// </summary>
	private string ResolveBufferName(string blockName)
	{
		if (blockName.StartsWith("type_", StringComparison.Ordinal) && !bufferNames.Contains(blockName) && bufferNames.Contains(blockName["type_".Length..]))
		{
			return blockName["type_".Length..];
		}
		return blockName;
	}

	/// <summary>
	/// A storage buffer that holds one unsized array, which is how HLSLcc writes a StructuredBuffer: <c>buffer B { T B_buf[]; }</c>, and
	/// SPIRV-Cross with an instance: <c>buffer B { T _m0[]; } B_1;</c>. A <c>readonly</c> buffer becomes <c>StructuredBuffer&lt;T&gt; B</c>,
	/// any other a <c>RWStructuredBuffer&lt;T&gt;</c> at the register of its binding (see <see cref="GlesUavRegisters"/>), and the array
	/// member reads and writes it.
	/// </summary>
	private void RegisterStorageBuffer(GlslBlockDefinition block)
	{
		if (block.Members is not [{ Declarators: [{ IsArray: true, ArraySize: null } array] } member] || member.Type.IsArray || block.IsInstanceArray)
		{
			throw new GlslTranslationException($"The storage buffer {block.BlockName} is not a single unsized array.");
		}
		GlslType element = context.ResolveType(member.Type.Name);
		if (!element.IsNumeric && element.Base != GlslBaseType.Struct)
		{
			throw new GlslTranslationException($"The storage buffer {block.BlockName} holds {element}.");
		}
		// SPIRV-Cross names the block after the HLSL type (type_StructuredBuffer_float4) when it has not been renamed; then the
		// instance has the resource name.
		string name = block.InstanceName is not null && block.BlockName.StartsWith("type_", StringComparison.Ordinal) ? block.InstanceName : block.BlockName;
		context.NeedsShaderModel5 = true;
		GlslSymbol symbol = new(array.Name, element.WithArray(-1), name, HlslPrecedence.Primary);
		if (block.InstanceName is null)
		{
			context.Globals[array.Name] = symbol;
		}
		else
		{
			// The instance has no HLSL name: its member is the buffer itself, as for uniform block instances.
			context.Structs[block.BlockName] = new GlslStructInfo(block.BlockName, [symbol]);
			context.Globals[block.InstanceName] = new GlslSymbol(block.InstanceName, GlslType.Struct(block.BlockName), string.Empty, HlslPrecedence.Primary);
		}
		if (TryRegisterRawBuffer(block, array, element, name))
		{
			return;
		}
		string text = block.Qualifiers.IsReadOnly
			? $"StructuredBuffer<{element.ToHlsl()}> {name};"
			: $"{(block.Qualifiers.IsCoherent ? "globallycoherent " : string.Empty)}RWStructuredBuffer<{element.ToHlsl()}> {name}{GlesUavRegisters.GetRegister(block.Qualifiers)};";
		declarations.Add(new HlslDeclaration(HlslDeclarationKind.Texture, name, text, [name]));
	}

	/// <summary>
	/// An image becomes an HLSL RWTexture of the element type its format layout qualifier gives, at the register of its binding.
	/// </summary>
	private void RegisterImage(GlslVariableDeclaration declaration, GlslDeclarator declarator)
	{
		GlslType type = context.ResolveType(declaration.Type.Name);
		if (type.Image is null)
		{
			throw new GlslTranslationException($"Images ({declaration.Type.Name}) are not supported.");
		}
		if (declarator.IsArray || declaration.Type.IsArray)
		{
			throw new GlslTranslationException($"Image arrays are not supported ({declarator.Name}).");
		}
		int components = declaration.Qualifiers.Layout.Select(l => GlslImageInfo.GetFormatComponents(l.Name)).FirstOrDefault(c => c > 0);
		GlslImageInfo info = components > 0 ? type.Image with { Components = components } : type.Image;
		type = type with { Image = info };
		context.NeedsShaderModel5 = true;
		context.Globals[declarator.Name] = new GlslSymbol(declarator.Name, type, declarator.Name, HlslPrecedence.Primary);
		string coherent = declaration.Qualifiers.IsCoherent ? "globallycoherent " : string.Empty;
		string text = $"{coherent}{info.HlslType} {declarator.Name}{GlesUavRegisters.GetRegister(declaration.Qualifiers)};";
		declarations.Add(new HlslDeclaration(HlslDeclarationKind.Texture, declarator.Name, text, [declarator.Name]));
	}

	/// <summary>
	/// Translates a uniform: a block or struct member, or a loose uniform. Returns its symbol and its HLSL declaration with semicolon.
	/// </summary>
	private (GlslSymbol Symbol, string Line) TranslateUniformMember(GlslVariableDeclaration declaration, GlslDeclarator declarator, bool blockRowMajor)
	{
		string glslName = declarator.Name;
		string name = glslName.StartsWith(UnusedPrefix, StringComparison.Ordinal) ? glslName[UnusedPrefix.Length..] : glslName;
		GlslType baseType = context.ResolveType(declaration.Type.Name);
		GlslType type = ResolveDeclaratorType(baseType, declaration.Type, declarator);

		if (type.IsArray && GlslMatrixColumns.TryCreate(name, type.Element, type.ArrayLength, out GlslMatrixColumns? columns))
		{
			GlslSymbol matrix = new(glslName, type, columns.HlslName, HlslPrecedence.Primary, columns);
			return (matrix, $"{columns.Declaration};");
		}

		string arraySuffix = type.IsArray ? string.Create(CultureInfo.InvariantCulture, $"[{type.ArrayLength}]") : string.Empty;
		if (type.Element.IsMatrix)
		{
			bool rowMajor = declaration.Qualifiers.HasLayout("row_major") || (blockRowMajor && !declaration.Qualifiers.HasLayout("column_major"));
			GlslType element = type.Element;
			if (rowMajor)
			{
				// A row-major GLSL matrix holds the transposed values Unity wrote for the Direct3D matrix, which is exactly the transposed
				// representation the output uses.
				return (new GlslSymbol(glslName, type, name, HlslPrecedence.Primary), $"{element.ToHlsl()} {name}{arraySuffix};");
			}
			if (type.IsArray)
			{
				throw new GlslTranslationException($"Column-major matrix arrays are not supported ({name}).");
			}
			string declared = string.Create(CultureInfo.InvariantCulture, $"float{element.Rows}x{element.Columns}");
			return (new GlslSymbol(glslName, type, name, HlslPrecedence.Primary, null, true), $"{declared} {name};");
		}
		return (new GlslSymbol(glslName, type, name, HlslPrecedence.Primary), $"{type.Element.ToHlsl()} {name}{arraySuffix};");
	}

	private GlslType ResolveDeclaratorType(GlslType baseType, GlslTypeSpecifier specifier, GlslDeclarator declarator)
	{
		GlslStatementWriter sizes = new(context, expressions, string.Empty);
		return sizes.ResolveDeclaratorType(baseType, specifier, declarator);
	}

	private void RegisterGlobal(GlslVariableDeclaration declaration)
	{
		string storage = declaration.Qualifiers.Storage;
		bool vertex = context.Stage == GlesShaderStage.Vertex;
		switch (storage)
		{
			case "uniform":
				foreach (GlslDeclarator declarator in declaration.Declarators)
				{
					RegisterUniform(declaration, declarator);
				}
				return;
			case "in" or "attribute":
			case "varying" when !vertex:
				AddInterface(inputs, declaration);
				return;
			case "out":
			case "varying" when vertex:
				AddInterface(outputs, declaration);
				return;
			case "inout" when !vertex:
				// Framebuffer fetch: an output that starts with the render target's value, see GlesFramebufferFetch.
				AddInterface(outputs, declaration);
				return;
			case "inout":
				throw new GlslTranslationException("inout variables are only valid in fragment shaders.");
			case "shared" when context.Stage == GlesShaderStage.Compute:
				RegisterGroupShared(declaration);
				return;
			case "const" or "":
				temporaries.Add(declaration);
				return;
			default:
				throw new GlslTranslationException($"'{storage}' variables are not supported.");
		}
	}

	private void AddInterface(List<GlesInterfaceVariable> list, GlslVariableDeclaration declaration)
	{
		GlslType baseType = context.ResolveType(declaration.Type.Name);
		foreach (GlslDeclarator declarator in declaration.Declarators)
		{
			GlslType type = ResolveDeclaratorType(baseType, declaration.Type, declarator);
			// Sized arrays are allowed: a varying array (such as the gl_TexCoord array of GLSL programs) is an array member whose
			// elements take consecutive semantic indices. The program rejects arrays where Direct3D has no such form.
			if (type.ArrayLength < 0 || !type.IsNumeric)
			{
				throw new GlslTranslationException($"The interface variable {declarator.Name} of type {type} is not supported.");
			}
			list.Add(new GlesInterfaceVariable(declarator.Name, type, declaration.Qualifiers));
		}
	}

	private void RegisterUniform(GlslVariableDeclaration declaration, GlslDeclarator declarator)
	{
		if (context.Stage == GlesShaderStage.Compute && declaration.Type.Name == "atomic_uint")
		{
			RegisterCounter(declarator);
			return;
		}
		if (declaration.Type.Name.Contains("sampler", StringComparison.Ordinal))
		{
			GlslType type = context.ResolveType(declaration.Type.Name);
			if (declarator.IsArray || declaration.Type.IsArray)
			{
				// A sampler array is an array of textures with one sampler state; each element is sampled at a literal index.
				type = ResolveDeclaratorType(type, declaration.Type, declarator);
			}
			GlslSamplerInfo info = type.Sampler!;
			string texture = GlslTextureCalls.GetTextureName(declarator.Name);
			context.Globals[declarator.Name] = new GlslSymbol(declarator.Name, type, texture, HlslPrecedence.Primary, null, false, GlslTextureCalls.GetVariableSamplerName(declarator.Name));
			string arraySuffix = type.IsArray ? string.Create(CultureInfo.InvariantCulture, $"[{type.ArrayLength}]") : string.Empty;
			string hlslType = info.ResultBase == GlslBaseType.Float && !info.IsMultisampled && !info.IsBuffer ? info.HlslTexture : info.HlslType;
			if (textureTypes.TryGetValue(texture, out string? existing))
			{
				if (!string.Equals(existing, hlslType + arraySuffix, StringComparison.Ordinal))
				{
					throw new GlslTranslationException($"The texture {texture} is sampled as {existing} and {hlslType}{arraySuffix}.");
				}
				return;
			}
			textureTypes.Add(texture, hlslType + arraySuffix);
			declarations.Add(new HlslDeclaration(HlslDeclarationKind.Texture, texture, $"{hlslType} {texture}{arraySuffix};", [texture]));
			return;
		}
		if (declaration.Type.Name.Contains("image", StringComparison.Ordinal))
		{
			RegisterImage(declaration, declarator);
			return;
		}
		(GlslSymbol symbol, string line) = TranslateUniformMember(declaration, declarator, false);
		context.Globals[declarator.Name] = symbol;
		string name = symbol.MatrixColumns?.HlslName ?? symbol.Hlsl;
		declarations.Add(new HlslDeclaration(HlslDeclarationKind.Global, name, line, [name]));
	}

	private void RegisterFunction(GlslFunctionDefinition function)
	{
		if (function.Name == "main")
		{
			if (function.Body is not null)
			{
				functions.Add(function);
			}
			return;
		}
		GlslType returnType = context.ResolveType(function.ReturnType.Name);
		List<GlslType> parameters = [];
		foreach (GlslParameter parameter in function.Parameters)
		{
			GlslType type = context.ResolveType(parameter.Type.Name);
			parameters.Add(parameter.IsArray || parameter.Type.IsArray ? type.WithArray(1) : type);
		}
		string hlslName = functionRenames.TryGetValue(function.Name, out string? renamed) ? renamed : GlslStatementWriter.SafeName(function.Name);
		if (!context.Functions.TryGetValue(function.Name, out List<GlslFunctionInfo>? overloads))
		{
			overloads = [];
			context.Functions.Add(function.Name, overloads);
		}
		if (!overloads.Any(o => o.Parameters.Select(p => p.ToHlsl()).SequenceEqual(parameters.Select(p => p.ToHlsl()), StringComparer.Ordinal)))
		{
			overloads.Add(new GlslFunctionInfo(function.Name, hlslName, returnType, parameters));
		}
		if (function.Body is not null)
		{
			functions.Add(function);
		}
	}

	/// <summary>
	/// Writes the stage.
	/// </summary>
	/// <param name="interfaceMembers">The HLSL expression for each input and output, by GLSL name, such as <c>i.texcoord</c>.</param>
	/// <param name="returnStatement">What a return in main becomes.</param>
	/// <exception cref="GlslTranslationException">The code uses something without an HLSL translation.</exception>
	public GlesStageOutput Translate(IReadOnlyDictionary<string, string> interfaceMembers, string returnStatement)
	{
		GlesStageOutput output = new();
		foreach (GlesInterfaceVariable variable in inputs.Concat(outputs))
		{
			if (!interfaceMembers.TryGetValue(variable.Name, out string? member))
			{
				throw new GlslTranslationException($"The interface variable {variable.Name} has no member.");
			}
			context.Globals[variable.Name] = new GlslSymbol(variable.Name, variable.Type, member, HlslPrecedence.Postfix);
			context.EntryVariables.Add(variable.Name);
		}

		HashSet<string> usedByHelpers = new(StringComparer.Ordinal);
		foreach (GlslFunctionDefinition function in functions.Where(f => f.Name != "main"))
		{
			GlslIdentifierCollector.Collect(function.Body, usedByHelpers);
		}

		GlslStatementWriter writer = new(context, expressions, returnStatement);
		string prefix = context.Stage switch
		{
			GlesShaderStage.Vertex => "vert_",
			GlesShaderStage.Fragment => "frag_",
			_ => "kernel_",
		};
		List<GlslVariableDeclaration> locals = [];
		foreach (GlslVariableDeclaration temporary in temporaries)
		{
			if (temporary.Declarators.Any(d => usedByHelpers.Contains(d.Name)))
			{
				output.Helpers.Add($"{writer.TranslateDeclaration(temporary, true, name => $"{prefix}{name}", true)};");
			}
			else
			{
				locals.Add(temporary);
			}
		}

		Dictionary<string, GlslType> arrays = new(StringComparer.Ordinal);
		foreach (GlslVariableDeclaration local in locals)
		{
			if (local.Qualifiers.Storage.Length == 0 && local.Declarators is [{ Initializer: null } declarator])
			{
				GlslType type = writer.ResolveDeclaratorType(context.ResolveType(local.Type.Name), local.Type, declarator);
				if (type.IsArray && type.Element.IsNumeric)
				{
					arrays.Add(declarator.Name, type);
				}
			}
		}

		foreach (GlslFunctionDefinition function in functions)
		{
			if (function.Name == "main")
			{
				context.CurrentFunction = "main";
				context.PushScope();
				HashSet<string> userFunctions = new(context.Functions.Keys, StringComparer.Ordinal);
				Dictionary<string, GlslExpression[]> constants = GlslConstantArrays.Find(function.Body!, arrays.ToDictionary(p => p.Key, p => p.Value.ArrayLength, StringComparer.Ordinal),
					functions.Select(f => f.Body!), userFunctions, out int consumed);
				foreach (GlslVariableDeclaration local in locals)
				{
					if (local.Declarators is [{ } single] && constants.TryGetValue(single.Name, out GlslExpression[]? values))
					{
						output.EntryBody.Add($"\t{WriteConstantArray(single.Name, arrays[single.Name], values)};");
					}
					else
					{
						output.EntryBody.Add($"\t{writer.TranslateDeclaration(local, false)};");
					}
				}
				output.EndsWithReturn = writer.WriteStatements(function.Body!.Statements.Skip(consumed).ToList(), output.EntryBody, 1);
				context.PopScope();
			}
			else
			{
				output.Functions.Add((function.Name, TranslateFunction(function, writer)));
			}
			context.CurrentFunction = null;
		}

		output.Helpers.InsertRange(0, context.HelperTexts);
		output.Declarations.AddRange(declarations);
		output.GroupShared.AddRange(groupShared);
		foreach (string sampler in context.SampledTextures.Select(GlslTextureCalls.GetSamplerName).Concat(context.InlineSamplers).Distinct(StringComparer.Ordinal))
		{
			output.Declarations.Add(new HlslDeclaration(HlslDeclarationKind.Sampler, sampler, $"SamplerState {sampler};", [sampler]));
		}
		foreach ((int index, GlslBaseType component) in context.FramebufferInputs)
		{
			output.Declarations.Add(GlesFramebufferFetch.Declaration(index, component));
		}
		if (context.ComparedTextures.Count > 0)
		{
			output.Declarations.Add(new HlslDeclaration(HlslDeclarationKind.Sampler, GlslTextureCalls.ComparisonSamplerName,
				$"SamplerComparisonState {GlslTextureCalls.ComparisonSamplerName};", [GlslTextureCalls.ComparisonSamplerName]));
		}
		if (context.MultiviewViews > 0 || context.BuiltinsUsed.Contains("gl_ViewID_OVR") || context.BuiltinsUsed.Contains("gl_ViewIndex"))
		{
			output.Declarations.Add(GlesBuiltinVariables.MultiviewDeclaration(context.MultiviewViews > 0 ? context.MultiviewViews : 2));
		}
		output.BuiltinsUsed.UnionWith(context.BuiltinsUsed);
		output.Issues.AddRange(context.Issues);
		output.NeedsShaderModel5 = context.NeedsShaderModel5;
		output.EarlyFragmentTests = context.EarlyFragmentTests;
		return output;
	}

	/// <summary>
	/// Writes a constant array that main filled element by element, and declares it.
	/// </summary>
	private string WriteConstantArray(string name, GlslType type, GlslExpression[] values)
	{
		string hlslName = GlslStatementWriter.SafeName(name);
		string elements = string.Join(", ", values.Select(v => expressions.Translate(v).At(HlslPrecedence.Assignment)));
		context.DeclareLocal(new GlslSymbol(name, type, hlslName, HlslPrecedence.Primary));
		return string.Create(CultureInfo.InvariantCulture, $"static const {type.Element.ToHlsl()} {hlslName}[{type.ArrayLength}] = {{ {elements} }}");
	}

	private string TranslateFunction(GlslFunctionDefinition function, GlslStatementWriter writer)
	{
		context.CurrentFunction = function.Name;
		context.PushScope();
		GlslType returnType = context.ResolveType(function.ReturnType.Name);
		List<string> parameters = [];
		List<GlslType> parameterTypes = [];
		foreach (GlslParameter parameter in function.Parameters)
		{
			GlslType type = context.ResolveType(parameter.Type.Name);
			if (parameter.IsArray || parameter.Type.IsArray)
			{
				GlslExpression? size = parameter.IsArray ? parameter.ArraySize : parameter.Type.ArraySize;
				type = type.WithArray(size is null ? throw new GlslTranslationException("Unsized array parameters are not supported.") : writer.EvaluateSize(size, parameter.Name));
			}
			if (type.Base == GlslBaseType.Sampler)
			{
				throw new GlslTranslationException("Sampler parameters are not supported.");
			}
			parameterTypes.Add(type);
			string name = GlslStatementWriter.SafeName(parameter.Name.Length == 0 ? $"unused{parameters.Count}" : parameter.Name);
			string qualifier = parameter.Qualifier is "out" or "inout" ? $"{parameter.Qualifier} " : string.Empty;
			string suffix = type.IsArray ? string.Create(CultureInfo.InvariantCulture, $"[{type.ArrayLength}]") : string.Empty;
			parameters.Add($"{qualifier}{type.Element.ToHlsl()} {name}{suffix}");
			context.DeclareLocal(new GlslSymbol(parameter.Name, type, name, HlslPrecedence.Primary));
		}
		string hlslName = context.Functions[function.Name].FirstOrDefault(o => o.Parameters.Select(p => p.ToHlsl()).SequenceEqual(parameterTypes.Select(p => p.ToHlsl()), StringComparer.Ordinal))?.HlslName
			?? GlslStatementWriter.SafeName(function.Name);
		List<string> lines = [$"{returnType.ToHlsl()} {hlslName}({string.Join(", ", parameters)})", "{"];
		writer.WriteStatements(function.Body!.Statements, lines, 1);
		lines.Add("}");
		context.PopScope();
		return string.Join("\n", lines);
	}
}
