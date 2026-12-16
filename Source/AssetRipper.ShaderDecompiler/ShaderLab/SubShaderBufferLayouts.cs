using AssetRipper.Import.Logging;
using AssetRipper.ShaderDecompiler.Blobs;
using AssetRipper.ShaderDecompiler.Hlsl;
using AssetRipper.ShaderDecompiler.Programs;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedPass;
using AssetRipper.SourceGenerated.Subclasses.SerializedProgram;
using AssetRipper.SourceGenerated.Subclasses.SerializedShader;
using AssetRipper.SourceGenerated.Subclasses.SerializedSubShader;

namespace AssetRipper.ShaderDecompiler.ShaderLab;

/// <summary>
/// The layouts of the constant buffers that the SRP Batcher needs to be the same in every pass of a sub-shader, merged from
/// the programs of all its passes.
/// </summary>
/// <remarks>
/// <para>
/// Unity records only the members a program uses, so each pass on its own knows only part of <c>UnityPerMaterial</c> and
/// <c>UnityPerDraw</c>, and its declaration has padding where the other passes have members. The SRP Batcher keeps one copy of
/// a material's <c>UnityPerMaterial</c> data for every pass and requires the buffer to be the same in all of them. These layouts
/// put every member any pass of the sub-shader uses at the offset Unity recorded, so <see cref="HlslDeclarationBuilder"/> can
/// declare the buffer identically in every pass. The compiler drops members a program does not read, so a declaration with
/// more members compiles to the same program.
/// </para>
/// <para>
/// A buffer is left out when its members cannot be merged (a name at two offsets or with two types, overlapping members, or
/// two sizes, which also means the original was not compatible with the SRP Batcher) or when it holds structs, whose types
/// depend on the variant. Each pass then declares it as before.
/// </para>
/// </remarks>
internal sealed class SubShaderBufferLayouts
{
	/// <summary>
	/// The material buffer of the Scriptable Render Pipelines, which every pass that uses it declares, even passes whose programs read none of it.
	/// </summary>
	public const string PerMaterialBuffer = "UnityPerMaterial";

	/// <summary>
	/// The per-object buffer of Unity's shader libraries, which the SRP Batcher fills for every draw.
	/// </summary>
	public const string PerDrawBuffer = "UnityPerDraw";

	private readonly Dictionary<string, ConstantBufferLayout> layouts = new(StringComparer.Ordinal);
	private readonly Dictionary<ISerializedPass, ShaderPassPrograms> passPrograms = new(ReferenceEqualityComparer.Instance);

	/// <summary>
	/// The merged layout of each buffer that can be declared the same way in every pass, by buffer name.
	/// </summary>
	public IReadOnlyDictionary<string, ConstantBufferLayout> Layouts => layouts;

	/// <summary>
	/// The programs and variants of <paramref name="pass"/> that <see cref="Read"/> collected, or null. Collecting them again
	/// gives the same result, so the pass writer reuses them; grouping thousands of programs into variants is not cheap.
	/// </summary>
	public ShaderPassPrograms? GetPrograms(ISerializedPass pass)
	{
		return passPrograms.GetValueOrDefault(pass);
	}

	/// <summary>
	/// The buffers whose layouts are merged.
	/// </summary>
	public static IReadOnlyList<string> BufferNames { get; } = [PerMaterialBuffer, PerDrawBuffer];

	/// <summary>
	/// Whether <paramref name="name"/> is declared by every pass of a sub-shader that has a layout for it, even when the pass's programs do not use it.
	/// </summary>
	public static bool IsDeclaredInEveryPass(string name)
	{
		return string.Equals(name, PerMaterialBuffer, StringComparison.Ordinal);
	}

	/// <summary>
	/// Merges the buffer layouts of <paramref name="buffers"/>, the constant buffers of every program of a sub-shader.
	/// </summary>
	public static SubShaderBufferLayouts Create(IEnumerable<ConstantBuffer> buffers)
	{
		Dictionary<string, ConstantBufferLayout> merged = new(StringComparer.Ordinal);
		HashSet<string> excluded = new(StringComparer.Ordinal);
		foreach (ConstantBuffer buffer in buffers)
		{
			if (!BufferNames.Contains(buffer.Name, StringComparer.Ordinal))
			{
				continue;
			}
			if (buffer.Structs.Count > 0)
			{
				excluded.Add(buffer.Name);
				continue;
			}
			if (!merged.TryGetValue(buffer.Name, out ConstantBufferLayout? layout))
			{
				layout = new ConstantBufferLayout();
				merged.Add(buffer.Name, layout);
			}
			layout.Add(buffer, true);
		}

		SubShaderBufferLayouts result = new();
		foreach ((string name, ConstantBufferLayout layout) in merged)
		{
			if (!layout.HasConflict && !excluded.Contains(name) && layout.Size > 0)
			{
				result.layouts.Add(name, layout);
			}
		}
		return result;
	}

	/// <summary>
	/// Reads the constant buffers of every program of every pass of <paramref name="subShader"/> and merges their layouts.
	/// </summary>
	/// <remarks>
	/// The parameters are read the way <see cref="PassProgramWriter"/> reads them for conversion, including the common
	/// parameters of Unity 2021.2 and later, for the variants it writes: with a variant limit, the programs of the variants
	/// past the limit are not read. A program whose parameters cannot be read leaves the sub-shader without merged
	/// layouts, so every pass is declared as before.
	/// </remarks>
	/// <param name="shader">The parsed shader.</param>
	/// <param name="subShader">The sub-shader.</param>
	/// <param name="blob">The selected platform's blob.</param>
	/// <param name="platform">The selected platform.</param>
	/// <param name="version">The Unity version.</param>
	/// <param name="buildTarget">The build target.</param>
	/// <param name="maxVariantsPerPass">The variants written per pass, 0 for all, see <see cref="ShaderDecompilerOptions.MaxVariantsPerPass"/>.</param>
	public static SubShaderBufferLayouts Read(ISerializedShader shader, ISerializedSubShader subShader, ShaderPlatformBlob blob, GPUPlatform platform, UnityVersion version, BuildTarget buildTarget, int maxVariantsPerPass)
	{
		List<ConstantBuffer> buffers = [];
		Dictionary<ISerializedPass, ShaderPassPrograms> collected = new(ReferenceEqualityComparer.Instance);
		try
		{
			foreach (ISerializedPass pass in subShader.Passes)
			{
				if (pass.GetType_() is SerializedPassType.UsePass or SerializedPassType.GrabPass)
				{
					continue;
				}
				Dictionary<int, string> nameTable = ShaderNameTable.Create(pass);
				ShaderPassPrograms programs = ShaderVariantCollector.Collect(shader, pass, platform, version, buildTarget, blob);
				collected[pass] = programs;
				if (programs.Variants.Count == 0)
				{
					continue;
				}
				List<ShaderPassVariant> written = PassProgramWriter.OrderVariants(programs.Variants);
				if (maxVariantsPerPass > 0 && written.Count > maxVariantsPerPass)
				{
					written.RemoveRange(maxVariantsPerPass, written.Count - maxVariantsPerPass);
				}
				HashSet<(uint, uint?, ShaderType)> seen = [];
				foreach (ShaderSubProgramReference subProgram in written.SelectMany(v => v.Stages.Values))
				{
					if (!seen.Add((subProgram.BlobIndex, subProgram.ParameterBlobIndex, subProgram.Stage)))
					{
						continue;
					}
					ShaderParameters parameters = subProgram.ParameterBlobIndex is { } parameterIndex
						? blob.GetParameterEntry(parameterIndex)
						: blob.GetSubProgram(subProgram.BlobIndex).EmbeddedParameters ?? new ShaderParameters();
					ISerializedProgram program = GetSerializedProgram(pass, subProgram.Stage, platform);
					parameters = CommonParameterMerger.Merge(parameters, program.Has_CommonParameters() ? program.CommonParameters : null, nameTable);
					buffers.AddRange(parameters.ConstantBuffers);
				}
			}
		}
		catch (Exception ex)
		{
			Logger.Verbose(LogCategory.Export, $"Shader '{shader.Name}': the constant buffers of a sub-shader could not be read for the SRP Batcher layouts: {ex.Message}");
			return new SubShaderBufferLayouts();
		}
		SubShaderBufferLayouts result = Create(buffers);
		foreach ((ISerializedPass pass, ShaderPassPrograms programs) in collected)
		{
			result.passPrograms.Add(pass, programs);
		}
		return result;
	}

	/// <summary>
	/// The serialized program whose common parameters a stage's sub-programs use; Unity files every Vulkan sub-program under the vertex program.
	/// </summary>
	private static ISerializedProgram GetSerializedProgram(ISerializedPass pass, ShaderType stage, GPUPlatform platform)
	{
		if (platform == GPUPlatform.Vulkan)
		{
			return pass.ProgVertex;
		}
		return stage switch
		{
			ShaderType.Vertex => pass.ProgVertex,
			ShaderType.Geometry => pass.ProgGeometry,
			ShaderType.Hull => pass.ProgHull,
			ShaderType.Domain => pass.ProgDomain,
			_ => pass.ProgFragment,
		};
	}
}
