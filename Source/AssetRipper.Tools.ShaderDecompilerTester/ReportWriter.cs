using AssetRipper.ShaderDecompiler.Results;
using AssetRipper.ShaderDecompiler.Validation;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// Writes report.json and summary.txt.
/// </summary>
internal static class ReportWriter
{
	/// <summary>
	/// Writes both reports into the output folder.
	/// </summary>
	public static void Write(TesterOptions options, IReadOnlyList<ShaderTestResult> results)
	{
		Summary summary = Summary.Create(results);
		WriteJson(Path.Combine(options.Output, "report.json"), options, results, summary);
		File.WriteAllText(Path.Combine(options.Output, "summary.txt"), summary.ToText(), new UTF8Encoding(false));
	}

	private static void WriteJson(string path, TesterOptions options, IReadOnlyList<ShaderTestResult> results, Summary summary)
	{
		using FileStream stream = File.Create(path);
		JsonWriterOptions writerOptions = new();
		writerOptions.Indented = true;
		using Utf8JsonWriter writer = new(stream, writerOptions);
		writer.WriteStartObject();
		writer.WriteStartArray("inputs");
		foreach (string input in options.Inputs)
		{
			writer.WriteStringValue(input);
		}
		writer.WriteEndArray();
		writer.WriteString("requestedPlatform", options.Platform?.ToString() ?? "auto");
		writer.WriteNumber("maxVariantsPerPass", options.MaxVariants);
		summary.WriteJson(writer);

		writer.WriteStartArray("shaders");
		foreach (ShaderTestResult result in results)
		{
			WriteShader(writer, result);
		}
		writer.WriteEndArray();
		writer.WriteEndObject();
	}

	private static void WriteShader(Utf8JsonWriter writer, ShaderTestResult test)
	{
		ShaderDecompilationResult result = test.Result;
		writer.WriteStartObject();
		writer.WriteString("name", result.ShaderName);
		writer.WriteString("collection", test.Collection);
		writer.WriteNumber("pathId", test.PathId);
		writer.WriteString("file", test.File);
		writer.WriteString("platform", result.Platform.ToString());
		WriteStrings(writer, "availablePlatforms", result.AvailablePlatforms.Select(p => p.ToString()));
		writer.WriteString("status", result.Status.ToString());
		WriteStrings(writer, "reasons", result.Reasons);
		writer.WriteNumber("seconds", Math.Round(test.Seconds, 3));
		writer.WriteNumber("passCount", result.Passes.Count);
		writer.WriteNumber("variantsFound", result.Passes.Sum(p => p.VariantsFound));
		writer.WriteNumber("variantsEmitted", result.Passes.Sum(p => p.VariantsEmitted));
		WriteStrings(writer, "unsupportedInstructions", result.Passes.SelectMany(p => p.Variants).SelectMany(v => v.Stages).SelectMany(s => s.UnsupportedInstructions).Select(OpcodeOf).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
		WriteStrings(writer, "unhandledInstructions", result.Passes.SelectMany(p => p.Variants).SelectMany(v => v.Stages).SelectMany(s => s.UnhandledInstructions).Select(OpcodeOf).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

		writer.WriteStartArray("passes");
		foreach (PassReport pass in result.Passes)
		{
			writer.WriteStartObject();
			writer.WriteNumber("subShader", pass.SubShaderIndex);
			writer.WriteNumber("pass", pass.PassIndex);
			writer.WriteString("kind", pass.Kind);
			writer.WriteString("name", pass.Name);
			writer.WriteString("status", pass.Status.ToString());
			WriteStrings(writer, "reasons", pass.Reasons);
			writer.WriteString("target", pass.Target);
			writer.WriteNumber("subProgramsFound", pass.SubProgramsFound);
			writer.WriteNumber("variantsFound", pass.VariantsFound);
			writer.WriteNumber("variantsEmitted", pass.VariantsEmitted);
			WriteStrings(writer, "unsupportedStages", pass.UnsupportedStages);
			WriteStrings(writer, "rejectedSamplers", test.RejectedSamplers.GetValueOrDefault(pass) ?? []);

			writer.WriteStartArray("variants");
			foreach (VariantReport variant in pass.Variants)
			{
				writer.WriteStartObject();
				WriteStrings(writer, "keywords", variant.Keywords);
				writer.WriteBoolean("emitted", variant.Emitted);
				writer.WriteString("status", variant.Status.ToString());
				WriteStrings(writer, "reasons", variant.Reasons);
				writer.WriteStartArray("stages");
				foreach (StageReport stage in variant.Stages)
				{
					writer.WriteStartObject();
					writer.WriteString("stage", stage.Stage);
					writer.WriteString("programType", stage.ProgramType);
					writer.WriteNumber("blobIndex", stage.BlobIndex);
					writer.WriteString("status", stage.Status.ToString());
					WriteStrings(writer, "reasons", stage.Reasons);
					WriteStrings(writer, "unsupportedInstructions", stage.UnsupportedInstructions);
					WriteStrings(writer, "unhandledInstructions", stage.UnhandledInstructions);
					writer.WriteEndObject();
				}
				writer.WriteEndArray();
				if (test.Compiles.TryGetValue(variant, out List<CompileResult>? compiles))
				{
					writer.WriteStartArray("compile");
					foreach (CompileResult compile in compiles)
					{
						writer.WriteStartObject();
						writer.WriteString("stage", compile.Stage);
						writer.WriteString("profile", compile.Profile);
						writer.WriteString("compiler", compile.Compiler);
						writer.WriteBoolean("success", compile.Success);
						WriteStrings(writer, "errorCodes", compile.ErrorCodes);
						if (!compile.Success)
						{
							writer.WriteString("messages", Truncate(compile.Messages, 2000));
						}
						if (compile.Match is { } match)
						{
							WriteMatch(writer, match);
						}
						writer.WriteEndObject();
					}
					writer.WriteEndArray();
				}
				writer.WriteEndObject();
			}
			writer.WriteEndArray();
			writer.WriteEndObject();
		}
		writer.WriteEndArray();
		writer.WriteEndObject();
	}

	private static void WriteMatch(Utf8JsonWriter writer, ProgramMatch match)
	{
		writer.WriteStartObject("match");
		writer.WriteBoolean("inputSignature", match.InputSignatureMatches);
		writer.WriteBoolean("outputSignature", match.OutputSignatureMatches);
		writer.WriteBoolean("patchConstantSignature", match.PatchConstantSignatureMatches);
		writer.WriteBoolean("stageDeclarations", match.StageDeclarationsMatch);
		writer.WriteNumber("originalInstructions", match.OriginalInstructionCount);
		writer.WriteNumber("recompiledInstructions", match.RecompiledInstructionCount);
		writer.WriteNumber("opcodeSimilarity", Math.Round(match.OpcodeSimilarity, 4));
		writer.WriteNumber("constantBufferVariables", match.ConstantBufferVariables);
		writer.WriteNumber("constantBufferVariablesMatched", match.ConstantBufferVariablesMatched);
		writer.WriteBoolean("constantBufferSizes", match.ConstantBufferSizesMatch);
		writer.WriteNumber("bindings", match.Bindings);
		writer.WriteNumber("bindingsMatched", match.BindingsMatched);
		WriteStrings(writer, "mismatches", match.Mismatches);
		writer.WriteStartObject("opcodeDifferences");
		foreach ((string opcode, int delta) in match.OpcodeDifferences.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			writer.WriteNumber(opcode, delta);
		}
		writer.WriteEndObject();
		writer.WriteEndObject();
	}

	/// <summary>
	/// The first word of an instruction text: the DXBC opcode or the USIL instruction type.
	/// </summary>
	public static string OpcodeOf(string instruction)
	{
		int space = instruction.IndexOf(' ', StringComparison.Ordinal);
		return space < 0 ? instruction : instruction[..space];
	}

	private static string Truncate(string text, int length)
	{
		return text.Length <= length ? text : text[..length];
	}

	private static void WriteStrings(Utf8JsonWriter writer, string name, IEnumerable<string> values)
	{
		writer.WriteStartArray(name);
		foreach (string value in values)
		{
			writer.WriteStringValue(value);
		}
		writer.WriteEndArray();
	}

	/// <summary>
	/// Totals over all shaders.
	/// </summary>
	private sealed class Summary
	{
		public int Shaders { get; private set; }
		public Dictionary<string, int> ShaderStatus { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> PassStatus { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> PassKinds { get; } = new(StringComparer.Ordinal);
		public int SubPrograms { get; private set; }
		public int VariantsFound { get; private set; }
		public int VariantsEmitted { get; private set; }
		public Dictionary<string, int> VariantStatus { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> StageStatus { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> StageFailures { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> Unsupported { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> Unhandled { get; } = new(StringComparer.Ordinal);
		public int VertexCompiled { get; private set; }
		public int VertexOk { get; private set; }
		public int FragmentCompiled { get; private set; }
		public int FragmentOk { get; private set; }
		public int ComputeCompiled { get; private set; }
		public int ComputeOk { get; private set; }
		public int DxcCompiled { get; private set; }
		public int DxcOk { get; private set; }
		public Dictionary<string, int> OtherStagesCompiled { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> OtherStagesOk { get; } = new(StringComparer.Ordinal);
		public int VariantsCompiled { get; private set; }
		public int VariantsBothOk { get; private set; }
		public Dictionary<string, int> CompileErrors { get; } = new(StringComparer.Ordinal);
		public MatchTotals Match { get; } = new();
		public Dictionary<string, int> CompileErrorLines { get; } = new(StringComparer.Ordinal);
		public int SamplerPassesChecked { get; private set; }
		public int SamplerPassesRejected { get; private set; }
		public int SamplerShadersRejected { get; private set; }
		public Dictionary<string, int> RejectedSamplers { get; } = new(StringComparer.Ordinal);

		public static Summary Create(IReadOnlyList<ShaderTestResult> results)
		{
			Summary summary = new();
			summary.Shaders = results.Count;
			foreach (ShaderTestResult test in results)
			{
				Increment(summary.ShaderStatus, test.Result.Status.ToString());
				summary.SamplerPassesChecked += test.RejectedSamplers.Count;
				summary.SamplerPassesRejected += test.RejectedSamplers.Values.Count(r => r.Count > 0);
				summary.SamplerShadersRejected += test.RejectedSamplers.Values.Any(r => r.Count > 0) ? 1 : 0;
				foreach (string name in test.RejectedSamplers.Values.SelectMany(r => r))
				{
					Increment(summary.RejectedSamplers, name);
				}
				foreach (PassReport pass in test.Result.Passes)
				{
					Increment(summary.PassStatus, pass.Status.ToString());
					Increment(summary.PassKinds, pass.Kind);
					summary.SubPrograms += pass.SubProgramsFound;
					summary.VariantsFound += pass.VariantsFound;
					summary.VariantsEmitted += pass.VariantsEmitted;
					foreach (VariantReport variant in pass.Variants)
					{
						if (!variant.Emitted)
						{
							continue;
						}
						Increment(summary.VariantStatus, variant.Status.ToString());
						foreach (StageReport stage in variant.Stages)
						{
							Increment(summary.StageStatus, $"{stage.Stage} {stage.Status}");
							foreach (string reason in stage.Reasons.Where(_ => stage.Status == DecompilationStatus.Failed))
							{
								Increment(summary.StageFailures, Shorten(reason));
							}
							foreach (string instruction in stage.UnsupportedInstructions)
							{
								Increment(summary.Unsupported, OpcodeOf(instruction));
							}
							foreach (string instruction in stage.UnhandledInstructions)
							{
								Increment(summary.Unhandled, OpcodeOf(instruction));
							}
						}
						if (test.Compiles.TryGetValue(variant, out List<CompileResult>? compiles))
						{
							summary.VariantsCompiled++;
							bool allOk = true;
							foreach (CompileResult compile in compiles)
							{
								switch (compile.Stage)
								{
									case "vertex":
										summary.VertexCompiled++;
										summary.VertexOk += compile.Success ? 1 : 0;
										break;
									case "fragment":
										summary.FragmentCompiled++;
										summary.FragmentOk += compile.Success ? 1 : 0;
										break;
									case ComputeShaderTestRunner.StageName:
										summary.ComputeCompiled++;
										summary.ComputeOk += compile.Success ? 1 : 0;
										break;
									default:
										// Geometry, hull and domain stages.
										Increment(summary.OtherStagesCompiled, compile.Stage);
										if (compile.Success)
										{
											Increment(summary.OtherStagesOk, compile.Stage);
										}
										break;
								}
								allOk &= compile.Success;
								if (string.Equals(compile.Compiler, DxcStageCompiler.CompilerName, StringComparison.Ordinal))
								{
									summary.DxcCompiled++;
									summary.DxcOk += compile.Success ? 1 : 0;
								}
								if (compile.Match is { } match)
								{
									summary.Match.Add(compile.Stage, match);
								}
								foreach (string code in compile.ErrorCodes)
								{
									Increment(summary.CompileErrors, code);
								}
								if (!compile.Success)
								{
									Increment(summary.CompileErrorLines, FirstError(compile.Messages));
								}
							}
							summary.VariantsBothOk += allOk ? 1 : 0;
						}
					}
				}
			}
			return summary;
		}

		private static string FirstError(string messages)
		{
			foreach (string line in messages.Split('\n'))
			{
				int index = line.IndexOf("error X", StringComparison.Ordinal);
				if (index >= 0)
				{
					string text = line[index..].Trim();
					// Drop identifiers in quotes so the same kind of error groups together.
					return System.Text.RegularExpressions.Regex.Replace(text, "'[^']*'", "'…'");
				}
			}
			return messages.Length == 0 ? "(no message)" : Shorten(messages);
		}

		private static string Shorten(string text)
		{
			string line = text.Split('\n')[0].Trim();
			line = System.Text.RegularExpressions.Regex.Replace(line, @"\d+", "N");
			return line.Length > 160 ? line[..160] : line;
		}

		public static void Increment(Dictionary<string, int> counts, string key)
		{
			counts[key] = counts.GetValueOrDefault(key) + 1;
		}

		public void WriteJson(Utf8JsonWriter writer)
		{
			writer.WriteStartObject("summary");
			writer.WriteNumber("shaders", Shaders);
			WriteCounts(writer, "shaderStatus", ShaderStatus);
			WriteCounts(writer, "passKinds", PassKinds);
			WriteCounts(writer, "passStatus", PassStatus);
			writer.WriteNumber("subPrograms", SubPrograms);
			writer.WriteNumber("variantsFound", VariantsFound);
			writer.WriteNumber("variantsEmitted", VariantsEmitted);
			WriteCounts(writer, "variantStatus", VariantStatus);
			WriteCounts(writer, "stageStatus", StageStatus);
			WriteCounts(writer, "stageFailures", StageFailures);
			WriteCounts(writer, "unsupportedInstructions", Unsupported);
			WriteCounts(writer, "unhandledInstructions", Unhandled);
			writer.WriteStartObject("compile");
			writer.WriteNumber("variantsCompiled", VariantsCompiled);
			writer.WriteNumber("variantsBothStagesOk", VariantsBothOk);
			writer.WriteNumber("vertexCompiled", VertexCompiled);
			writer.WriteNumber("vertexOk", VertexOk);
			writer.WriteNumber("fragmentCompiled", FragmentCompiled);
			writer.WriteNumber("fragmentOk", FragmentOk);
			writer.WriteNumber("computeCompiled", ComputeCompiled);
			writer.WriteNumber("computeOk", ComputeOk);
			writer.WriteNumber("dxcCompiled", DxcCompiled);
			writer.WriteNumber("dxcOk", DxcOk);
			WriteCounts(writer, "otherStagesCompiled", OtherStagesCompiled);
			WriteCounts(writer, "otherStagesOk", OtherStagesOk);
			WriteCounts(writer, "errorCodes", CompileErrors);
			WriteCounts(writer, "firstErrors", CompileErrorLines);
			writer.WriteEndObject();
			writer.WriteStartObject("unitySamplerNames");
			writer.WriteNumber("passesChecked", SamplerPassesChecked);
			writer.WriteNumber("passesRejected", SamplerPassesRejected);
			writer.WriteNumber("shadersRejected", SamplerShadersRejected);
			WriteCounts(writer, "rejectedNames", RejectedSamplers);
			writer.WriteEndObject();
			Match.WriteJson(writer);
			writer.WriteEndObject();
		}

		public static void WriteCounts(Utf8JsonWriter writer, string name, Dictionary<string, int> counts)
		{
			writer.WriteStartObject(name);
			foreach ((string key, int value) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal))
			{
				writer.WriteNumber(key, value);
			}
			writer.WriteEndObject();
		}

		public string ToText()
		{
			StringBuilder builder = new();
			builder.AppendLine(CultureInfo.InvariantCulture, $"Shaders: {Shaders} ({FormatCounts(ShaderStatus)})");
			builder.AppendLine(CultureInfo.InvariantCulture, $"Passes: {FormatCounts(PassKinds)}; status {FormatCounts(PassStatus)}");
			builder.AppendLine(CultureInfo.InvariantCulture, $"Sub-programs: {SubPrograms}; variants found {VariantsFound}, written {VariantsEmitted} ({FormatCounts(VariantStatus)})");
			builder.AppendLine(CultureInfo.InvariantCulture, $"Stages: {FormatCounts(StageStatus)}");
			StringBuilder otherStages = new();
			foreach (string stage in (ReadOnlySpan<string>)["hull", "domain", "geometry"])
			{
				if (OtherStagesCompiled.TryGetValue(stage, out int compiled))
				{
					int ok = OtherStagesOk.GetValueOrDefault(stage);
					otherStages.Append(CultureInfo.InvariantCulture, $", {stage} {ok}/{compiled} ({Percent(ok, compiled)})");
				}
			}
			builder.AppendLine(CultureInfo.InvariantCulture, $"D3DCompile: vertex {VertexOk}/{VertexCompiled} ({Percent(VertexOk, VertexCompiled)}), fragment {FragmentOk}/{FragmentCompiled} ({Percent(FragmentOk, FragmentCompiled)}){otherStages}, {(otherStages.Length == 0 ? "both" : "all stages")} {VariantsBothOk}/{VariantsCompiled} ({Percent(VariantsBothOk, VariantsCompiled)})");
			if (ComputeCompiled > 0)
			{
				builder.AppendLine(CultureInfo.InvariantCulture, $"D3DCompile kernels: {ComputeOk}/{ComputeCompiled} ({Percent(ComputeOk, ComputeCompiled)})");
			}
			if (DxcCompiled > 0)
			{
				builder.AppendLine(CultureInfo.InvariantCulture, $"Compiled with DXC (stages from DXIL programs, included above): {DxcOk}/{DxcCompiled} ({Percent(DxcOk, DxcCompiled)})");
			}
			builder.AppendLine(CultureInfo.InvariantCulture, $"Unity sampler names: rejected in {SamplerPassesRejected}/{SamplerPassesChecked} passes ({SamplerShadersRejected} shaders)");
			Match.AppendText(builder);
			AppendTop(builder, "Samplers Unity would reject (passes)", RejectedSamplers, 15);
			AppendTop(builder, "Stage failures", StageFailures, 15);
			AppendTop(builder, "Unsupported DXBC instructions", Unsupported, 30);
			AppendTop(builder, "Unhandled USIL instructions", Unhandled, 30);
			AppendTop(builder, "Compile error codes", CompileErrors, 20);
			AppendTop(builder, "First compile errors", CompileErrorLines, 25);
			return builder.ToString();
		}

		public static string Percent(int part, int total)
		{
			return total == 0 ? "n/a" : (100.0 * part / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";
		}

		private static string FormatCounts(Dictionary<string, int> counts)
		{
			return string.Join(", ", counts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value}"));
		}

		public static void AppendTop(StringBuilder builder, string title, Dictionary<string, int> counts, int limit)
		{
			if (counts.Count == 0)
			{
				return;
			}
			builder.AppendLine();
			builder.AppendLine($"{title}:");
			foreach ((string key, int value) in counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(limit))
			{
				builder.AppendLine(CultureInfo.InvariantCulture, $"  {value,6}  {key}");
			}
		}
	}

	/// <summary>
	/// Totals of the comparisons between recompiled and original programs.
	/// </summary>
	private sealed class MatchTotals
	{
		private readonly Dictionary<string, int> compared = new(StringComparer.Ordinal);
		private readonly Dictionary<string, int> interfaceOk = new(StringComparer.Ordinal);
		private int inputSignatureOk;
		private int outputSignatureOk;
		private int patchSignatureOk;
		private int stageDeclarationsOk;
		private int variables;
		private int variablesOk;
		private int sizesOk;
		private int bindings;
		private int bindingsOk;
		private int sameInstructionCount;
		private int within10Percent;
		private long originalInstructions;
		private long recompiledInstructions;
		private double similarity;
		private readonly Dictionary<string, int> mismatchKinds = new(StringComparer.Ordinal);
		private readonly Dictionary<string, int> opcodesAdded = new(StringComparer.Ordinal);
		private readonly Dictionary<string, int> opcodesRemoved = new(StringComparer.Ordinal);

		private int Total => compared.Values.Sum();

		public void Add(string stage, ProgramMatch match)
		{
			Summary.Increment(compared, stage);
			if (match.InterfaceMatches)
			{
				Summary.Increment(interfaceOk, stage);
			}
			inputSignatureOk += match.InputSignatureMatches ? 1 : 0;
			outputSignatureOk += match.OutputSignatureMatches ? 1 : 0;
			patchSignatureOk += match.PatchConstantSignatureMatches ? 1 : 0;
			stageDeclarationsOk += match.StageDeclarationsMatch ? 1 : 0;
			variables += match.ConstantBufferVariables;
			variablesOk += match.ConstantBufferVariablesMatched;
			sizesOk += match.ConstantBufferSizesMatch ? 1 : 0;
			bindings += match.Bindings;
			bindingsOk += match.BindingsMatched;
			sameInstructionCount += match.OriginalInstructionCount == match.RecompiledInstructionCount ? 1 : 0;
			within10Percent += Math.Abs(match.RecompiledInstructionCount - match.OriginalInstructionCount) * 10 <= match.OriginalInstructionCount ? 1 : 0;
			originalInstructions += match.OriginalInstructionCount;
			recompiledInstructions += match.RecompiledInstructionCount;
			similarity += match.OpcodeSimilarity;
			foreach (string mismatch in match.Mismatches)
			{
				Summary.Increment(mismatchKinds, Kind(mismatch));
			}
			foreach ((string opcode, int delta) in match.OpcodeDifferences)
			{
				Dictionary<string, int> target = delta > 0 ? opcodesAdded : opcodesRemoved;
				target[opcode] = target.GetValueOrDefault(opcode) + Math.Abs(delta);
			}
		}

		private static string Kind(string mismatch)
		{
			int colon = mismatch.IndexOf(':', StringComparison.Ordinal);
			string head = colon < 0 ? mismatch : mismatch[..colon];
			if (head.StartsWith("binding ", StringComparison.Ordinal))
			{
				return "binding " + System.Text.RegularExpressions.Regex.Replace(mismatch[(colon + 1)..], @"\d+", "N").Trim();
			}
			if (head.Contains('.', StringComparison.Ordinal))
			{
				return "offset in " + head[..head.IndexOf('.', StringComparison.Ordinal)];
			}
			return head;
		}

		public void WriteJson(Utf8JsonWriter writer)
		{
			writer.WriteStartObject("match");
			Summary.WriteCounts(writer, "compared", compared);
			Summary.WriteCounts(writer, "interfaceMatches", interfaceOk);
			writer.WriteNumber("inputSignatureMatches", inputSignatureOk);
			writer.WriteNumber("outputSignatureMatches", outputSignatureOk);
			writer.WriteNumber("patchConstantSignatureMatches", patchSignatureOk);
			writer.WriteNumber("stageDeclarationMatches", stageDeclarationsOk);
			writer.WriteNumber("constantBufferVariables", variables);
			writer.WriteNumber("constantBufferVariablesMatched", variablesOk);
			writer.WriteNumber("constantBufferSizesMatch", sizesOk);
			writer.WriteNumber("bindings", bindings);
			writer.WriteNumber("bindingsMatched", bindingsOk);
			writer.WriteNumber("sameInstructionCount", sameInstructionCount);
			writer.WriteNumber("instructionCountWithin10Percent", within10Percent);
			writer.WriteNumber("originalInstructions", originalInstructions);
			writer.WriteNumber("recompiledInstructions", recompiledInstructions);
			writer.WriteNumber("meanOpcodeSimilarity", Total == 0 ? 0 : Math.Round(similarity / Total, 4));
			Summary.WriteCounts(writer, "mismatchKinds", mismatchKinds);
			Summary.WriteCounts(writer, "opcodesAdded", opcodesAdded);
			Summary.WriteCounts(writer, "opcodesRemoved", opcodesRemoved);
			writer.WriteEndObject();
		}

		public void AppendText(StringBuilder builder)
		{
			int total = Total;
			if (total == 0)
			{
				return;
			}
			StringBuilder stages = new();
			foreach (string stage in (ReadOnlySpan<string>)["vertex", "hull", "domain", "geometry", "fragment", ComputeShaderTestRunner.StageName])
			{
				if (compared.TryGetValue(stage, out int count))
				{
					stages.Append(CultureInfo.InvariantCulture, $"{(stages.Length == 0 ? string.Empty : ", ")}{stage} {interfaceOk.GetValueOrDefault(stage)}/{count}");
				}
			}
			builder.AppendLine(CultureInfo.InvariantCulture, $"Match with the original ({total} compiled stages): interface {interfaceOk.Values.Sum()}/{total} ({Summary.Percent(interfaceOk.Values.Sum(), total)}; {stages})");
			builder.AppendLine(CultureInfo.InvariantCulture, $"  signatures: input {Summary.Percent(inputSignatureOk, total)}, output {Summary.Percent(outputSignatureOk, total)}, patch constant {Summary.Percent(patchSignatureOk, total)}; stage declarations {Summary.Percent(stageDeclarationsOk, total)}");
			builder.AppendLine(CultureInfo.InvariantCulture, $"  cbuffer offsets {variablesOk}/{variables} ({Summary.Percent(variablesOk, variables)}), cbuffer sizes {Summary.Percent(sizesOk, total)}, bindings {bindingsOk}/{bindings} ({Summary.Percent(bindingsOk, bindings)})");
			builder.AppendLine(CultureInfo.InvariantCulture, $"  instructions: same count {Summary.Percent(sameInstructionCount, total)}, within 10% {Summary.Percent(within10Percent, total)}, total {recompiledInstructions}/{originalInstructions} ({(originalInstructions == 0 ? 0 : (double)recompiledInstructions / originalInstructions):0.000}x), mean opcode similarity {similarity / total:0.000}");
			Summary.AppendTop(builder, "Interface mismatches", mismatchKinds, 25);
			Summary.AppendTop(builder, "Opcodes the recompiled programs have more of", opcodesAdded, 15);
			Summary.AppendTop(builder, "Opcodes the recompiled programs have fewer of", opcodesRemoved, 15);
		}
	}
}
