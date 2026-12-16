using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Hlsl.Naming;
using System.Text.RegularExpressions;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Combines the translated vertex and fragment functions of one variant into HLSL: merged declarations, the stage structs
/// and the two entry functions.
/// </summary>
/// <remarks>
/// <para>
/// Metal links vertex outputs to fragment inputs by name, Direct3D by register, and FXC assigns registers in member order.
/// So that both stages agree, the fragment function takes the vertex output struct <c>v2f</c> itself. When the fragment
/// program declares its inputs with other names or types, they are copied into its own struct first.
/// </para>
/// <para>
/// Declarations both stages make are written once. A constant buffer one stage declares shorter is replaced by the longer
/// declaration when it is a prefix of it. A read-write resource keeps the UAV register the fragment stage declares it with.
/// Helper functions and constants that differ under one name are renamed in the fragment stage.
/// </para>
/// </remarks>
internal sealed partial class MetalVariantWriter
{
	/// <summary>
	/// The vertex input struct name.
	/// </summary>
	public const string VertexInputName = "appdata";

	/// <summary>
	/// The vertex output struct name, which is also the fragment input.
	/// </summary>
	public const string VertexOutputName = "v2f";

	/// <summary>
	/// The fragment input struct name, used when the fragment inputs differ from the vertex outputs.
	/// </summary>
	public const string FragmentInputName = "v2f_fragment";

	/// <summary>
	/// The fragment output struct name.
	/// </summary>
	public const string FragmentOutputName = "fout";

	private readonly MetalStageTranslation? vertex;
	private readonly MetalStageTranslation? fragment;

	/// <summary>
	/// Combines <paramref name="vertex"/> and <paramref name="fragment"/>; either may be null.
	/// </summary>
	/// <param name="vertex">The translated vertex function, or null.</param>
	/// <param name="fragment">The translated fragment function, or null.</param>
	/// <param name="vertexFailed">Whether the variant has a vertex program that could not be translated; a stub is written for it.</param>
	/// <param name="fragmentFailed">Whether the variant has a fragment program that could not be translated; a stub is written for it.</param>
	/// <param name="vertexMissing">Whether the variant has no vertex program although the pass needs one; a stub is written for it.</param>
	/// <param name="fragmentMissing">Whether the variant has no fragment program although the pass needs one; a stub is written for it.</param>
	public MetalVariantWriter(MetalStageTranslation? vertex, MetalStageTranslation? fragment, bool vertexFailed = false, bool fragmentFailed = false, bool vertexMissing = false, bool fragmentMissing = false)
	{
		this.vertex = vertex;
		this.fragment = fragment;
		MergeDeclarations();
		WriteCode();
		if ((vertexFailed || vertexMissing) && vertex is null)
		{
			// A stub keeps the shader importable; the report marks the stage as failed or missing.
			Code.Add(vertexFailed ? "// ERROR: the vertex program could not be translated; this is a stub." : "// ERROR: the variant has no Metal vertex program; this is a stub.");
			Code.Add($"float4 {HlslVariantWriter.VertexFunctionName}() : SV_POSITION");
			Code.Add("{");
			Code.Add("\treturn 0;");
			Code.Add("}");
		}
		if ((fragmentFailed || fragmentMissing) && fragment is null)
		{
			Code.Add(fragmentFailed ? "// ERROR: the fragment program could not be translated; this is a stub." : "// ERROR: the variant has no Metal fragment program; this is a stub.");
			Code.Add($"float4 {HlslVariantWriter.FragmentFunctionName}() : SV_Target");
			Code.Add("{");
			Code.Add("\treturn 0;");
			Code.Add("}");
		}
	}

	/// <summary>
	/// The merged declarations in output order.
	/// </summary>
	public List<MetalDeclaration> Declarations { get; } = [];

	/// <summary>
	/// The stage structs and entry functions.
	/// </summary>
	public List<string> Code { get; } = [];

	/// <summary>
	/// Declarations the two stages make differently and that could not be reconciled.
	/// </summary>
	public List<string> Conflicts { get; } = [];

	private readonly Dictionary<string, string> fragmentRenames = new(StringComparer.Ordinal);

	/// <summary>
	/// The fragment inputs copied from the vertex output struct, with the vertex output member each comes from.
	/// </summary>
	private readonly Dictionary<string, string> evaluatedInputs = new(StringComparer.Ordinal);

	private void MergeDeclarations()
	{
		List<MetalDeclaration> merged = [];
		if (vertex is not null)
		{
			merged.AddRange(vertex.Declarations);
		}
		if (fragment is not null)
		{
			foreach (MetalDeclaration declaration in fragment.Declarations)
			{
				int existingIndex = merged.FindIndex(d => d.Kind == declaration.Kind && string.Equals(d.Name, declaration.Name, StringComparison.Ordinal));
				if (existingIndex < 0)
				{
					merged.Add(fragmentRenames.Count == 0 ? declaration : declaration with { Lines = Rename(declaration.Lines) });
					continue;
				}
				MetalDeclaration existing = merged[existingIndex];
				if (existing.SameAs(declaration))
				{
					continue;
				}
				switch (declaration.Kind)
				{
					case MetalDeclarationKind.ConstantBuffer when IsPrefix(existing.Lines, declaration.Lines):
						merged[existingIndex] = declaration;
						break;
					case MetalDeclarationKind.ConstantBuffer when IsPrefix(declaration.Lines, existing.Lines):
						break;
					case MetalDeclarationKind.Buffer or MetalDeclarationKind.Texture when GetDeclarationWithRegister(existing, declaration) is { } withRegister:
						merged[existingIndex] = withRegister;
						break;
					case MetalDeclarationKind.Struct or MetalDeclarationKind.Constant or MetalDeclarationKind.Function:
						{
							string identifier = GetIdentifier(declaration);
							string renamed = identifier + "_fragment";
							fragmentRenames[identifier] = renamed;
							merged.Add(declaration with { Name = declaration.Name + "_fragment", Lines = Rename(declaration.Lines) });
						}
						break;
					default:
						Conflicts.Add($"The vertex and fragment programs declare {declaration.Name} differently.");
						break;
				}
			}
		}

		// A loose uniform that a constant buffer of the variant also declares belongs to that buffer.
		HashSet<string> bufferMembers = new(StringComparer.Ordinal);
		foreach (MetalDeclaration buffer in merged.Where(d => d.Kind == MetalDeclarationKind.ConstantBuffer))
		{
			bufferMembers.UnionWith(GetMemberNames(buffer));
		}
		merged.RemoveAll(d => d.Kind == MetalDeclarationKind.Global && bufferMembers.Contains(d.Name));
		foreach (IGrouping<string, string> member in merged.Where(d => d.Kind == MetalDeclarationKind.ConstantBuffer)
			.SelectMany(d => GetMemberNames(d).Select(m => (Member: m, Buffer: d.Name)))
			.GroupBy(p => p.Member, p => p.Buffer, StringComparer.Ordinal)
			.Where(g => g.Count() > 1))
		{
			Conflicts.Add($"The constant buffers {string.Join(" and ", member)} both declare {member.Key}.");
		}
		Declarations.AddRange(merged.OrderBy(d => (int)d.Kind));
	}

	/// <summary>
	/// The member names of a cbuffer declaration.
	/// </summary>
	public static IEnumerable<string> GetMemberNames(MetalDeclaration buffer)
	{
		foreach (string line in buffer.Lines)
		{
			Match match = MemberName().Match(line);
			if (match.Success)
			{
				yield return match.Groups[1].Value;
			}
		}
	}

	private static bool IsPrefix(IReadOnlyList<string> shorter, IReadOnlyList<string> longer)
	{
		// The closing "};" is not part of the comparison.
		if (shorter.Count > longer.Count)
		{
			return false;
		}
		for (int i = 0; i < shorter.Count - 1; i++)
		{
			if (!string.Equals(shorter[i], longer[i], StringComparison.Ordinal))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary>
	/// The declaration of a read-write resource that one stage declares with a UAV register and the other without it, or null
	/// when the two declarations differ in more than that.
	/// </summary>
	/// <remarks>
	/// Only fragment programs give their read-write resources a register (see <see cref="MslDeviceBuffers.GetRegister"/>).
	/// The original source declares the resource once for both stages, so the register applies to the vertex stage as well.
	/// </remarks>
	private static MetalDeclaration? GetDeclarationWithRegister(MetalDeclaration first, MetalDeclaration second)
	{
		if (first.Lines.Count != 1 || second.Lines.Count != 1)
		{
			return null;
		}
		bool firstHasRegister = UavRegister().IsMatch(first.Lines[0]);
		bool secondHasRegister = UavRegister().IsMatch(second.Lines[0]);
		if (firstHasRegister == secondHasRegister)
		{
			return null;
		}
		string firstWithout = UavRegister().Replace(first.Lines[0], ";");
		string secondWithout = UavRegister().Replace(second.Lines[0], ";");
		if (!string.Equals(firstWithout, secondWithout, StringComparison.Ordinal))
		{
			return null;
		}
		return firstHasRegister ? first : second;
	}

	private static string GetIdentifier(MetalDeclaration declaration)
	{
		int parenthesis = declaration.Name.IndexOf('(');
		return parenthesis < 0 ? declaration.Name : declaration.Name[..parenthesis];
	}

	private IReadOnlyList<string> Rename(IReadOnlyList<string> lines)
	{
		if (fragmentRenames.Count == 0)
		{
			return lines;
		}
		List<string> result = new(lines.Count);
		foreach (string line in lines)
		{
			string renamed = line;
			foreach ((string from, string to) in fragmentRenames)
			{
				renamed = Regex.Replace(renamed, $@"\b{Regex.Escape(from)}\b", to);
			}
			result.Add(renamed);
		}
		return result;
	}

	private void WriteCode()
	{
		if (vertex?.Input is { } vertexInput)
		{
			WriteStruct(VertexInputName, vertexInput.Members, withSemantics: true);
		}

		List<MetalIoMember> vertexOutputs = vertex?.Output is { } output ? [.. output.Members] : [];
		if (fragment?.Input is { } fragmentInputs)
		{
			// Interpolation is a property of the fragment input; Direct3D reads it from the vertex output struct the fragment function takes.
			for (int i = 0; i < vertexOutputs.Count; i++)
			{
				MetalIoMember? match = fragmentInputs.Members.FirstOrDefault(m => SameSemantic(m.Semantic, vertexOutputs[i].Semantic));
				if (match is not null && match.Interpolation.Length > 0)
				{
					vertexOutputs[i] = vertexOutputs[i] with { Interpolation = match.Interpolation };
				}
			}
		}
		if (vertex?.Output is not null)
		{
			WriteStruct(VertexOutputName, vertexOutputs, withSemantics: true);
		}

		List<string> fragmentParameters = [];
		List<string> fragmentPrologue = [];
		if (fragment is not null)
		{
			WriteFragmentInput(fragment, vertexOutputs, fragmentParameters, fragmentPrologue);
			if (fragment.Output is { } fragmentOutput)
			{
				WriteStruct(FragmentOutputName, fragmentOutput.Members, withSemantics: true);
			}
		}

		if (vertex is not null)
		{
			List<string> parameters = [];
			if (vertex.Input is { } input)
			{
				parameters.Add($"{VertexInputName} {input.ParameterName}");
			}
			parameters.AddRange(vertex.SpecialParameters.Select(p => $"{p.Type} {p.Name} : {p.Semantic}"));
			string returnType = vertex.Output is null ? "void" : VertexOutputName;
			Code.AddRange(vertex.FunctionAttributes);
			WriteFunction($"{returnType} {HlslVariantWriter.VertexFunctionName}({string.Join(", ", parameters)})", [.. vertex.Prologue], vertex.Body, rename: false);
		}
		if (fragment is not null)
		{
			string returnType = fragment.Output is null ? "void" : FragmentOutputName;
			fragmentPrologue.AddRange(fragment.Prologue);
			Code.AddRange(fragment.FunctionAttributes);
			WriteFunction($"{returnType} {HlslVariantWriter.FragmentFunctionName}({string.Join(", ", fragmentParameters)})", fragmentPrologue, EvaluateInputs(fragment.Body), rename: true);
		}
		// HLSLcc's temporaries that only hold samples of one texture are named after it (see HlslTextLocalNamer).
		string named = HlslTextLocalNamer.Apply(string.Join('\n', Code));
		Code.Clear();
		Code.AddRange(named.Split('\n'));
	}

	private void WriteFragmentInput(MetalStageTranslation stage, List<MetalIoMember> vertexOutputs, List<string> parameters, List<string> prologue)
	{
		List<MetalEntryParameter> specials = [.. stage.SpecialParameters];
		if (stage.Input is { } input)
		{
			bool linkable = vertex?.Output is not null && input.Members.All(m => vertexOutputs.Any(v => SameSemantic(v.Semantic, m.Semantic)));
			if (!linkable)
			{
				WriteStruct(FragmentInputName, input.Members, withSemantics: true);
				parameters.Add($"{FragmentInputName} {input.ParameterName}");
			}
			else
			{
				bool identical = input.Members.All(m => vertexOutputs.Any(v => SameSemantic(v.Semantic, m.Semantic) && v.Name == m.Name && v.Type == m.Type && v.ArrayLength == m.ArrayLength));
				string vertexParameter = identical ? input.ParameterName : input.ParameterName + "_vertex";
				parameters.Add($"{VertexOutputName} {vertexParameter}");
				if (!identical)
				{
					WriteStruct(FragmentInputName, input.Members, withSemantics: false);
					prologue.Add($"{FragmentInputName} {input.ParameterName};");
					foreach (MetalIoMember member in input.Members)
					{
						MetalIoMember source = vertexOutputs.First(v => SameSemantic(v.Semantic, member.Semantic));
						prologue.Add($"{input.ParameterName}.{member.Name} = {Convert($"{vertexParameter}.{source.Name}", source, member)};");
						// HLSL evaluates only inputs at other positions, not the copies.
						evaluatedInputs[$"{input.ParameterName}.{member.Name}"] = $"{vertexParameter}.{source.Name}";
					}
				}
				// System values the vertex output struct already carries are read from it, since a semantic can be an input only once.
				foreach (MetalEntryParameter special in specials.ToList())
				{
					MetalIoMember? carried = vertexOutputs.FirstOrDefault(v => SameSemantic(v.Semantic, special.Semantic));
					if (carried is not null)
					{
						prologue.Insert(0, $"{special.Type} {special.Name} = {vertexParameter}.{carried.Name};");
						specials.Remove(special);
					}
				}
			}
		}
		else if (vertex?.Output is not null && vertexOutputs.Count > 0 && specials.Count > 0)
		{
			// Take the vertex output as input anyway, so that the registers match.
			parameters.Add($"{VertexOutputName} vertexOutput");
			foreach (MetalEntryParameter special in specials.ToList())
			{
				MetalIoMember? carried = vertexOutputs.FirstOrDefault(v => SameSemantic(v.Semantic, special.Semantic));
				if (carried is not null)
				{
					prologue.Insert(0, $"{special.Type} {special.Name} = vertexOutput.{carried.Name};");
					specials.Remove(special);
				}
			}
		}
		parameters.AddRange(specials.Select(p => $"{p.Type} {p.Name} : {p.Semantic}"));
	}

	/// <summary>
	/// Points the <c>EvaluateAttribute*</c> calls of the fragment body at the vertex output members its copied inputs come from.
	/// </summary>
	private List<string> EvaluateInputs(List<string> body)
	{
		if (evaluatedInputs.Count == 0)
		{
			return body;
		}
		return body.Select(line => EvaluatedInput().Replace(line, match =>
			evaluatedInputs.TryGetValue(match.Groups[2].Value, out string? source) ? match.Groups[1].Value + source : match.Value)).ToList();
	}

	private static string Convert(string value, MetalIoMember source, MetalIoMember target)
	{
		if (source.Type == target.Type)
		{
			return value;
		}
		if (source.Type.Scalar == target.Type.Scalar && target.Type.ComponentCount < source.Type.ComponentCount && target.Type.ComponentCount > 0)
		{
			return $"{value}.{"xyzw"[..target.Type.ComponentCount]}";
		}
		return $"({target.Type.GetHlslName()}){value}";
	}

	private static bool SameSemantic(string a, string b)
	{
		return string.Equals(NormalizeSemantic(a), NormalizeSemantic(b), StringComparison.OrdinalIgnoreCase);
	}

	/// <summary>
	/// A semantic with index 0 written out, since <c>TEXCOORD</c> and <c>TEXCOORD0</c> are the same.
	/// </summary>
	private static string NormalizeSemantic(string semantic)
	{
		return semantic.Length > 0 && char.IsDigit(semantic[^1]) ? semantic : semantic + "0";
	}

	private void WriteStruct(string name, IReadOnlyList<MetalIoMember> members, bool withSemantics)
	{
		Code.Add($"struct {name}");
		Code.Add("{");
		foreach (MetalIoMember member in members)
		{
			Code.Add("\t" + member.Declare(withSemantics));
		}
		Code.Add("};");
	}

	private void WriteFunction(string signature, List<string> prologue, List<string> body, bool rename)
	{
		Code.Add(signature);
		Code.Add("{");
		foreach (string line in rename ? Rename(prologue) : prologue)
		{
			Code.Add("\t" + line);
		}
		foreach (string line in rename ? Rename(body) : body)
		{
			Code.Add("\t" + line);
		}
		Code.Add("}");
	}

	[GeneratedRegex(@"^\t+\w+\s+(\w+)(\[\d+\])*;$")]
	private static partial Regex MemberName();

	[GeneratedRegex(@" : register\(u\d+\);$")]
	private static partial Regex UavRegister();

	[GeneratedRegex(@"(EvaluateAttribute(?:Centroid|AtSample|Snapped)\()(\w+\.\w+)")]
	private static partial Regex EvaluatedInput();
}
