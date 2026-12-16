using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Gles;

internal sealed partial class GlslStageTranslator
{
	/// <summary>
	/// The suffix HLSLcc gives the atomic counter of an append, consume or counter buffer.
	/// </summary>
	public const string CounterSuffix = "_counter";

	private readonly List<(string Name, string Text)> groupShared = [];

	/// <summary>
	/// The thread group size of a compute kernel's <c>local_size</c> layout, or empty.
	/// </summary>
	public IReadOnlyList<int> LocalSize => context.LocalSize;

	/// <summary>
	/// Names the thread ID parameters of a compute kernel, see <see cref="GlesBuiltinVariables.ComputeParameters"/>, so that no
	/// name in <paramref name="taken"/> is one of them: a parameter would hide a uniform, buffer or texture of the same name in
	/// the kernel, and clash with a local. A taken name gets the lowest number after it that is free.
	/// </summary>
	/// <param name="taken">The names the kernel's source uses.</param>
	/// <returns>The HLSL name of each thread ID built-in, by GLSL name.</returns>
	public IReadOnlyDictionary<string, string> NameComputeParameters(IReadOnlySet<string> taken)
	{
		HashSet<string> used = new(taken, StringComparer.Ordinal);
		foreach ((string builtin, string _, string name, string _) in GlesBuiltinVariables.ComputeParameters)
		{
			string chosen = name;
			for (int suffix = 1; used.Contains(chosen); suffix++)
			{
				chosen = string.Create(CultureInfo.InvariantCulture, $"{name}{suffix}");
			}
			used.Add(chosen);
			context.ComputeParameterNames[builtin] = chosen;
		}
		return context.ComputeParameterNames;
	}

	/// <summary>
	/// The size of one dimension of a compute kernel's <c>local_size</c> layout; a dimension without one is 1.
	/// </summary>
	private static int GetLocalSize(GlslQualifiers qualifiers, string name)
	{
		return int.TryParse(qualifiers.GetLayout(name), NumberStyles.None, CultureInfo.InvariantCulture, out int size) && size > 0 ? size : 1;
	}

	/// <summary>
	/// A <c>shared</c> variable of a compute kernel becomes a <c>groupshared</c> variable of the same type.
	/// </summary>
	private void RegisterGroupShared(GlslVariableDeclaration declaration)
	{
		GlslType baseType = context.ResolveType(declaration.Type.Name);
		foreach (GlslDeclarator declarator in declaration.Declarators)
		{
			if (declarator.Initializer is not null)
			{
				throw new GlslTranslationException($"The shared variable {declarator.Name} has an initializer.");
			}
			GlslType type = ResolveDeclaratorType(baseType, declaration.Type, declarator);
			if (type.ArrayLength < 0)
			{
				throw new GlslTranslationException($"The shared variable {declarator.Name} is an unsized array.");
			}
			string name = GlslStatementWriter.SafeName(declarator.Name);
			context.Globals[declarator.Name] = new GlslSymbol(declarator.Name, type, name, HlslPrecedence.Primary);
			string arraySuffix = type.IsArray ? string.Create(CultureInfo.InvariantCulture, $"[{type.ArrayLength}]") : string.Empty;
			groupShared.Add((name, $"groupshared {type.Element.ToHlsl()} {name}{arraySuffix};"));
		}
		context.NeedsShaderModel5 = true;
	}

	/// <summary>
	/// Declares a raw buffer of a compute kernel as a byte address buffer: HLSLcc writes a ByteAddressBuffer as a storage buffer of
	/// one unsized array of words (<c>buffer B { uint B_buf[]; }</c>), and a StructuredBuffer as one of structs, even when the struct
	/// holds one word. Elements of the array are read and written as words at four times their index, see
	/// <see cref="GlslExpressionTranslator"/>.
	/// </summary>
	/// <returns>Whether the buffer is a raw buffer and was declared.</returns>
	private bool TryRegisterRawBuffer(GlslBlockDefinition block, GlslDeclarator array, GlslType element, string name)
	{
		if (context.Stage != GlesShaderStage.Compute || block.InstanceName is not null || !element.IsScalar
			|| element.Base is not (GlslBaseType.UInt or GlslBaseType.Int or GlslBaseType.Float))
		{
			return false;
		}
		context.RawBuffers[array.Name] = name;
		string text = block.Qualifiers.IsReadOnly
			? $"ByteAddressBuffer {name};"
			: $"{(block.Qualifiers.IsCoherent ? "globallycoherent " : string.Empty)}RWByteAddressBuffer {name}{GlesUavRegisters.GetRegister(block.Qualifiers)};";
		declarations.Add(new HlslDeclaration(HlslDeclarationKind.Texture, name, text, [name]));
		return true;
	}

	/// <summary>
	/// The atomic counter HLSLcc declares for the hidden counter of a structured buffer, <c>&lt;buffer&gt;_counter</c>: it stands for
	/// the buffer, whose IncrementCounter and DecrementCounter the counter functions become.
	/// </summary>
	private void RegisterCounter(GlslDeclarator declarator)
	{
		if (!declarator.Name.EndsWith(CounterSuffix, StringComparison.Ordinal) || declarator.Name.Length == CounterSuffix.Length || declarator.IsArray)
		{
			throw new GlslTranslationException($"The atomic counter {declarator.Name} is not the counter of a buffer.");
		}
		string buffer = declarator.Name[..^CounterSuffix.Length];
		context.Globals[declarator.Name] = new GlslSymbol(declarator.Name, GlslType.UInt, buffer, HlslPrecedence.Primary);
		context.NeedsShaderModel5 = true;
	}
}
