using AssetRipper.ShaderDecompiler.Results;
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
						writer.WriteBoolean("success", compile.Success);
						WriteStrings(writer, "errorCodes", compile.ErrorCodes);
						if (!compile.Success)
						{
							writer.WriteString("messages", Truncate(compile.Messages, 2000));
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

	/// <summary>
	/// The first word of an instruction text: the DXBC opcode or the USIL instruction type.
	/// </summary>
	public static string OpcodeOf(string instruction)
	{
		int space = instruction.IndexOf(' ', StringComparison.Ordinal);
		return space < 0 ? instruction : instruction[..space];
	}

	private static string Truncate(string text, int length) => text.Length <= length ? text : text[..length];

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
		public int VariantsCompiled { get; private set; }
		public int VariantsBothOk { get; private set; }
		public Dictionary<string, int> CompileErrors { get; } = new(StringComparer.Ordinal);
		public Dictionary<string, int> CompileErrorLines { get; } = new(StringComparer.Ordinal);

		public static Summary Create(IReadOnlyList<ShaderTestResult> results)
		{
			Summary summary = new();
			summary.Shaders = results.Count;
			foreach (ShaderTestResult test in results)
			{
				Increment(summary.ShaderStatus, test.Result.Status.ToString());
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
								bool isVertex = string.Equals(compile.Stage, "vertex", StringComparison.Ordinal);
								if (isVertex)
								{
									summary.VertexCompiled++;
									summary.VertexOk += compile.Success ? 1 : 0;
								}
								else
								{
									summary.FragmentCompiled++;
									summary.FragmentOk += compile.Success ? 1 : 0;
								}
								allOk &= compile.Success;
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

		private static void Increment(Dictionary<string, int> counts, string key)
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
			WriteCounts(writer, "errorCodes", CompileErrors);
			WriteCounts(writer, "firstErrors", CompileErrorLines);
			writer.WriteEndObject();
			writer.WriteEndObject();
		}

		private static void WriteCounts(Utf8JsonWriter writer, string name, Dictionary<string, int> counts)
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
			builder.AppendLine(CultureInfo.InvariantCulture, $"D3DCompile: vertex {VertexOk}/{VertexCompiled} ({Percent(VertexOk, VertexCompiled)}), fragment {FragmentOk}/{FragmentCompiled} ({Percent(FragmentOk, FragmentCompiled)}), both {VariantsBothOk}/{VariantsCompiled} ({Percent(VariantsBothOk, VariantsCompiled)})");
			AppendTop(builder, "Stage failures", StageFailures, 15);
			AppendTop(builder, "Unsupported DXBC instructions", Unsupported, 30);
			AppendTop(builder, "Unhandled USIL instructions", Unhandled, 30);
			AppendTop(builder, "Compile error codes", CompileErrors, 20);
			AppendTop(builder, "First compile errors", CompileErrorLines, 25);
			return builder.ToString();
		}

		private static string Percent(int part, int total) => total == 0 ? "n/a" : (100.0 * part / total).ToString("0.0", CultureInfo.InvariantCulture) + "%";

		private static string FormatCounts(Dictionary<string, int> counts)
		{
			return string.Join(", ", counts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value}"));
		}

		private static void AppendTop(StringBuilder builder, string title, Dictionary<string, int> counts, int limit)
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
}
