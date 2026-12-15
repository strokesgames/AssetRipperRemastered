using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.DirectX;
using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedProperty;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;

namespace AssetRipper.ShaderDecompiler.Validation;

/// <summary>
/// A structural check of the constant buffer rules of Unity's SRP Batcher, from the reflection data of compiled programs.
/// </summary>
/// <remarks>
/// <para>
/// Unity decides whether a sub-shader is SRP Batcher compatible from the constant buffers of its compiled programs. This
/// check applies the rules that depend only on those buffers, so the decompiled output can be compared with the original
/// without Unity: <c>UnityPerMaterial</c> must have the same size in every program of the sub-shader that uses it, each of its
/// members must be at the same offset wherever it is used, and no material property may be read from another buffer. It is
/// an approximation: Unity's own check (<c>ShaderUtil</c>) also looks at the pipeline and the built-in per-draw buffer.
/// </para>
/// <para>
/// <see cref="CompareDeclarations"/> checks the decompiled text itself: whether every pass and variant of a sub-shader declares a
/// buffer with the same members.
/// </para>
/// </remarks>
public static class SrpBatcherCheck
{
	/// <summary>
	/// The material buffer of the Scriptable Render Pipelines.
	/// </summary>
	public const string PerMaterialBuffer = "UnityPerMaterial";

	/// <summary>
	/// The per-object buffer of Unity's shader libraries.
	/// </summary>
	public const string PerDrawBuffer = "UnityPerDraw";

	private const int VariableUsedFlag = 2;

	/// <summary>
	/// The constant buffers of a recompiled DXBC program, with the members the program reads marked as used.
	/// </summary>
	/// <returns>The buffers, or an empty list when the container has no reflection data.</returns>
	public static IReadOnlyList<ReflectedConstantBuffer> Reflect(byte[] bytecode)
	{
		try
		{
			DxbcResourceDefinitions? resources = DxbcContainer.Parse(bytecode).ResourceDefinitions;
			if (resources is null)
			{
				return [];
			}
			List<ReflectedConstantBuffer> result = [];
			foreach (DxbcConstantBufferDescription buffer in resources.ConstantBuffers)
			{
				List<ReflectedConstantBufferMember> members = [];
				foreach (DxbcConstantBufferVariable variable in buffer.Variables)
				{
					members.Add(new ReflectedConstantBufferMember(variable.Name, variable.StartOffset, (variable.Flags & VariableUsedFlag) != 0));
				}
				result.Add(new ReflectedConstantBuffer(buffer.Name, buffer.Size, members));
			}
			return result;
		}
		catch (DxbcException)
		{
			return [];
		}
	}

	/// <summary>
	/// The constant buffers Unity recorded for the original program of a stage decompiled with
	/// <see cref="ShaderDecompilerOptions.KeepOriginalPrograms"/>. Unity records only the members a program uses.
	/// </summary>
	/// <returns>The buffers, or null when the stage kept no parameters.</returns>
	public static IReadOnlyList<ReflectedConstantBuffer>? FromOriginal(StageReport stage)
	{
		if (stage.Parameters is not { } parameters)
		{
			return null;
		}
		List<ReflectedConstantBuffer> result = [];
		foreach (ConstantBuffer buffer in parameters.ConstantBuffers)
		{
			List<ReflectedConstantBufferMember> members = [];
			foreach (ConstantBufferParameter parameter in buffer.Parameters)
			{
				if (!parameter.Name.Contains('.', StringComparison.Ordinal))
				{
					members.Add(new ReflectedConstantBufferMember(parameter.Name, parameter.Index, true));
				}
			}
			foreach (StructParameter structParameter in buffer.Structs)
			{
				members.Add(new ReflectedConstantBufferMember(structParameter.Name, structParameter.Index, true));
			}
			result.Add(new ReflectedConstantBuffer(buffer.Name, buffer.Size, members));
		}
		return result;
	}

	/// <summary>
	/// The part of <paramref name="buffers"/> that <see cref="Evaluate"/> reads: <c>UnityPerMaterial</c> with its used members, and
	/// the used members of other buffers that are material properties. Keeping only this part saves memory over many programs.
	/// </summary>
	public static IReadOnlyList<ReflectedConstantBuffer> KeepRelevant(IReadOnlyList<ReflectedConstantBuffer> buffers, IReadOnlySet<string> materialProperties)
	{
		List<ReflectedConstantBuffer> result = [];
		foreach (ReflectedConstantBuffer buffer in buffers)
		{
			bool perMaterial = string.Equals(buffer.Name, PerMaterialBuffer, StringComparison.Ordinal);
			List<ReflectedConstantBufferMember> members = buffer.Members.Where(m => m.Used && (perMaterial || materialProperties.Contains(m.Name))).ToList();
			if (perMaterial || members.Count > 0)
			{
				result.Add(new ReflectedConstantBuffer(buffer.Name, buffer.Size, members));
			}
		}
		return result;
	}

	/// <summary>
	/// The names a material sets in constant buffers: its numeric properties, and the scale and offset, texel size and
	/// HDR decode values of its texture properties.
	/// </summary>
	public static HashSet<string> GetMaterialPropertyNames(ISerializedShader shader)
	{
		HashSet<string> names = new(StringComparer.Ordinal);
		foreach (ISerializedProperty property in shader.PropInfo.Props)
		{
			string name = property.Name.String;
			if (property.GetType_() == SerializedPropertyType.Texture)
			{
				names.Add($"{name}_ST");
				names.Add($"{name}_TexelSize");
				names.Add($"{name}_HDR");
			}
			else
			{
				names.Add(name);
			}
		}
		return names;
	}

	/// <summary>
	/// Applies the SRP Batcher's constant buffer rules to the programs of one sub-shader.
	/// </summary>
	/// <param name="programs">The constant buffers of every program of every pass of the sub-shader.</param>
	/// <param name="materialProperties">The names a material sets, see <see cref="GetMaterialPropertyNames"/>.</param>
	/// <returns>Null when the rules hold, otherwise the first rule that fails.</returns>
	public static string? Evaluate(IEnumerable<IReadOnlyList<ReflectedConstantBuffer>> programs, IReadOnlySet<string> materialProperties)
	{
		int? size = null;
		Dictionary<string, int> offsets = new(StringComparer.Ordinal);
		foreach (IReadOnlyList<ReflectedConstantBuffer> program in programs)
		{
			foreach (ReflectedConstantBuffer buffer in program)
			{
				bool perMaterial = string.Equals(buffer.Name, PerMaterialBuffer, StringComparison.Ordinal);
				if (perMaterial)
				{
					if (!buffer.Members.Any(m => m.Used))
					{
						continue;
					}
					int rounded = RoundUp(buffer.Size);
					if (size is { } expected && expected != rounded)
					{
						return $"{PerMaterialBuffer} has the sizes {expected} and {rounded}.";
					}
					size = rounded;
				}
				foreach (ReflectedConstantBufferMember member in buffer.Members)
				{
					if (!member.Used)
					{
						continue;
					}
					if (perMaterial)
					{
						if (offsets.TryGetValue(member.Name, out int offset) && offset != member.Offset)
						{
							return $"{PerMaterialBuffer}.{member.Name} is at the offsets {offset} and {member.Offset}.";
						}
						offsets[member.Name] = member.Offset;
					}
					else if (materialProperties.Contains(member.Name))
					{
						return $"The material property {member.Name} is read from {buffer.Name}.";
					}
				}
			}
		}
		return null;
	}

	/// <summary>
	/// Compares the declarations of buffer <paramref name="bufferName"/> in the program blocks of the passes of one sub-shader.
	/// </summary>
	/// <param name="programs">The HLSL program block of each pass, see <see cref="PassReport.HlslProgram"/>.</param>
	/// <param name="bufferName">The buffer name, such as <c>UnityPerMaterial</c>.</param>
	public static DeclarationComparison CompareDeclarations(IEnumerable<string> programs, string bufferName)
	{
		HashSet<string> distinct = new(StringComparer.Ordinal);
		int passes = 0;
		int declaring = 0;
		foreach (string program in programs)
		{
			if (program.Length == 0)
			{
				continue;
			}
			passes++;
			List<string> declarations = FindDeclarations(program, bufferName);
			if (declarations.Count > 0)
			{
				declaring++;
			}
			distinct.UnionWith(declarations);
		}
		return new DeclarationComparison(passes, declaring, distinct.Count);
	}

	/// <summary>
	/// The declarations of buffer <paramref name="bufferName"/> in an HLSL program, each normalized to its members without
	/// indentation and without a register binding.
	/// </summary>
	public static List<string> FindDeclarations(string program, string bufferName)
	{
		List<string> result = [];
		string[] lines = program.Split('\n');
		for (int i = 0; i < lines.Length; i++)
		{
			string header = lines[i].Trim();
			if (!header.StartsWith("cbuffer ", StringComparison.Ordinal))
			{
				continue;
			}
			string name = header["cbuffer ".Length..];
			int end = name.IndexOfAny([' ', ':', '{']);
			if (end >= 0)
			{
				name = name[..end];
			}
			if (!string.Equals(name, bufferName, StringComparison.Ordinal))
			{
				continue;
			}
			List<string> members = [];
			for (i++; i < lines.Length; i++)
			{
				string line = lines[i].Trim();
				if (string.Equals(line, "};", StringComparison.Ordinal))
				{
					break;
				}
				if (!string.Equals(line, "{", StringComparison.Ordinal))
				{
					members.Add(line);
				}
			}
			result.Add(string.Join('\n', members));
		}
		return result;
	}

	private static int RoundUp(int value)
	{
		return (value + 15) & ~15;
	}
}

/// <summary>
/// A constant buffer of a compiled program.
/// </summary>
/// <param name="Name">The buffer name.</param>
/// <param name="Size">The size in bytes.</param>
/// <param name="Members">The members.</param>
public sealed record class ReflectedConstantBuffer(string Name, int Size, IReadOnlyList<ReflectedConstantBufferMember> Members);

/// <summary>
/// A member of a <see cref="ReflectedConstantBuffer"/>.
/// </summary>
/// <param name="Name">The member name.</param>
/// <param name="Offset">The byte offset.</param>
/// <param name="Used">Whether the program reads it.</param>
public sealed record class ReflectedConstantBufferMember(string Name, int Offset, bool Used);

/// <summary>
/// How the passes of one sub-shader declare a buffer.
/// </summary>
/// <param name="Passes">The passes with a program block.</param>
/// <param name="DeclaringPasses">The passes that declare the buffer at least once.</param>
/// <param name="DistinctDeclarations">The number of different declarations of the buffer over all passes and variants.</param>
public sealed record class DeclarationComparison(int Passes, int DeclaringPasses, int DistinctDeclarations)
{
	/// <summary>
	/// Whether any pass declares the buffer.
	/// </summary>
	public bool Declared => DeclaringPasses > 0;

	/// <summary>
	/// Whether every declaration of the buffer has the same members.
	/// </summary>
	public bool Identical => DistinctDeclarations == 1;

	/// <summary>
	/// Whether every pass declares the buffer, always with the same members.
	/// </summary>
	public bool IdenticalInEveryPass => Identical && DeclaringPasses == Passes;
}
