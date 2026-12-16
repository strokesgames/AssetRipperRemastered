namespace AssetRipper.ShaderDecompiler.Gles;

/// <summary>
/// The state shared while translating one GLSL stage: scopes, types, functions, the helpers and resources the output needs,
/// and the features that could not be translated exactly.
/// </summary>
internal sealed class GlesTranslationContext
{
	private readonly List<Dictionary<string, GlslSymbol>> scopes = [];
	private readonly List<string> helperOrder = [];
	private readonly Dictionary<string, string> helpers = new(StringComparer.Ordinal);

	/// <summary>
	/// Creates a context.
	/// </summary>
	public GlesTranslationContext(GlesShaderStage stage)
	{
		Stage = stage;
	}

	/// <summary>
	/// The stage being translated.
	/// </summary>
	public GlesShaderStage Stage { get; }

	/// <summary>
	/// Global symbols: uniforms, interface variables, temporaries and constants.
	/// </summary>
	public Dictionary<string, GlslSymbol> Globals { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Struct types by name.
	/// </summary>
	public Dictionary<string, GlslStructInfo> Structs { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// User functions by GLSL name; a name can have several overloads.
	/// </summary>
	public Dictionary<string, List<GlslFunctionInfo>> Functions { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Built-in variables the stage reads or writes, by GLSL name.
	/// </summary>
	public HashSet<string> BuiltinsUsed { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Texture names sampled through a regular sampler state.
	/// </summary>
	public HashSet<string> SampledTextures { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The word arrays of HLSLcc's raw buffers in a compute kernel, by GLSL name, with the HLSL name of the byte address buffer.
	/// </summary>
	public Dictionary<string, string> RawBuffers { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The sampler states that samples name themselves rather than taking them from the texture: the inline samplers of
	/// HLSLcc's combined samplers (<c>&lt;texture&gt;TEX_with_SMP&lt;sampler&gt;</c>).
	/// </summary>
	public HashSet<string> InlineSamplers { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// The thread group size of a compute kernel (its <c>local_size</c> layout), or empty.
	/// </summary>
	public int[] LocalSize { get; set; } = [];

	/// <summary>
	/// The HLSL parameter names of the thread ID built-ins of a compute kernel, by GLSL name, when they differ from
	/// <see cref="GlesBuiltinVariables.ComputeParameters"/>.
	/// </summary>
	public Dictionary<string, string> ComputeParameterNames { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Texture names the shader's properties mark as normal maps, see <see cref="Hlsl.NormalMapSamples"/>.
	/// </summary>
	public HashSet<string> NormalMapTextures { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Whether normal map samples are converted for a mobile program (<see cref="Hlsl.NormalMapSamples.Mobile"/>) instead of to the
	/// RGB form (<see cref="Hlsl.NormalMapSamples.Rgb"/>).
	/// </summary>
	public bool MobileNormalMaps { get; set; }

	/// <summary>
	/// Texture names sampled with a depth comparison.
	/// </summary>
	public HashSet<string> ComparedTextures { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Features that have no exact HLSL equivalent. A stage with issues is reported as partial.
	/// </summary>
	public List<string> Issues { get; } = [];

	/// <summary>
	/// Whether the output needs Shader Model 5 (for example for gather with a component).
	/// </summary>
	public bool NeedsShaderModel5 { get; set; }

	/// <summary>
	/// The number of views of an OVR_multiview program (<c>layout(num_views = N) in;</c>), or 0.
	/// </summary>
	public int MultiviewViews { get; set; }

	/// <summary>
	/// The name of the function being translated, or null outside functions.
	/// </summary>
	public string? CurrentFunction { get; set; }

	/// <summary>
	/// The interface variables, whose HLSL expressions are members of the entry point's input and output structs.
	/// </summary>
	public HashSet<string> EntryVariables { get; } = new(StringComparer.Ordinal);

	/// <summary>
	/// Fails when a function other than main uses <paramref name="name"/>, which becomes part of the entry point.
	/// </summary>
	/// <remarks>
	/// The interface variables and built-in variables become members of the entry point's structs and parameters, or locals it
	/// declares (framebuffer fetch, gl_FragCoord), which the HLSL of the other functions cannot see.
	/// </remarks>
	/// <exception cref="GlslTranslationException">The current function is not main.</exception>
	public void RequireEntryScope(string name)
	{
		if (CurrentFunction is not null && CurrentFunction != "main")
		{
			throw new GlslTranslationException($"{name} is used in the function {CurrentFunction}, outside main, where the entry point's inputs and outputs are not in scope.");
		}
	}

	/// <summary>
	/// Whether the fragment stage asks for early depth and stencil tests (<c>layout(early_fragment_tests) in;</c>).
	/// </summary>
	public bool EarlyFragmentTests { get; set; }

	/// <summary>
	/// Statements that must run before the statement being translated, without indentation: HLSL atomics return their original value
	/// through an out argument, so an atomic used as a value is written as a statement first (see <see cref="GlslAtomicCalls"/>).
	/// </summary>
	public List<string> PendingStatements { get; } = [];

	/// <summary>
	/// The number of temporaries made for <see cref="PendingStatements"/>, which keeps their names unique in the stage.
	/// </summary>
	public int TemporaryCount { get; set; }

	/// <summary>
	/// The render pass inputs the stage reads through framebuffer fetch built-ins, by index, with their component type
	/// (see <see cref="GlesFramebufferFetch"/>).
	/// </summary>
	public SortedDictionary<int, GlslBaseType> FramebufferInputs { get; } = [];

	/// <summary>
	/// The helper functions the translated code calls, in the order they were first needed.
	/// </summary>
	public IEnumerable<string> HelperTexts => helperOrder.Select(key => helpers[key]);

	/// <summary>
	/// Records an issue once.
	/// </summary>
	public void AddIssue(string issue)
	{
		if (!Issues.Contains(issue, StringComparer.Ordinal))
		{
			Issues.Add(issue);
		}
	}

	/// <summary>
	/// Adds a helper function to the output, once per key.
	/// </summary>
	public void RequireHelper(string key, string text)
	{
		if (helpers.TryAdd(key, text))
		{
			helperOrder.Add(key);
		}
	}

	/// <summary>
	/// Opens a block scope.
	/// </summary>
	public void PushScope()
	{
		scopes.Add(new Dictionary<string, GlslSymbol>(StringComparer.Ordinal));
	}

	/// <summary>
	/// Closes the innermost block scope.
	/// </summary>
	public void PopScope()
	{
		scopes.RemoveAt(scopes.Count - 1);
	}

	/// <summary>
	/// Declares a local variable or parameter in the innermost scope.
	/// </summary>
	public void DeclareLocal(GlslSymbol symbol)
	{
		scopes[^1][symbol.Name] = symbol;
	}

	/// <summary>
	/// Finds a local or global symbol, or null.
	/// </summary>
	public GlslSymbol? Find(string name)
	{
		for (int i = scopes.Count - 1; i >= 0; i--)
		{
			if (scopes[i].TryGetValue(name, out GlslSymbol? local))
			{
				return local;
			}
		}
		return Globals.TryGetValue(name, out GlslSymbol? global) ? global : null;
	}

	/// <summary>
	/// Resolves a type specifier to a type, including struct types.
	/// </summary>
	/// <exception cref="GlslTranslationException">The type is unknown or has no HLSL equivalent.</exception>
	public GlslType ResolveType(string name)
	{
		if (GlslType.TryParseBuiltin(name, out GlslType? type))
		{
			return type;
		}
		if (Structs.ContainsKey(name))
		{
			return GlslType.Struct(name);
		}
		throw new GlslTranslationException($"The type '{name}' has no HLSL translation.");
	}
}
