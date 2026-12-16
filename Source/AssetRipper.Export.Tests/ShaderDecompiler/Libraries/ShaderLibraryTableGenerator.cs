using AssetRipper.ShaderDecompiler.Validation;
using System.Text;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Libraries;

/// <summary>
/// Writes <c>ShaderLibraryTables.cs</c>, the tables of the shader libraries the decompiler can include, from Unity's library sources.
/// </summary>
/// <remarks>
/// Run it explicitly with <c>ASSETRIPPER_SHADER_LIBRARY_TABLES_OUTPUT</c> set to the file to write, and with the variables
/// of <see cref="UnityLibrarySources"/>.
/// </remarks>
internal class ShaderLibraryTableGenerator
{
	public const string OutputVariable = "ASSETRIPPER_SHADER_LIBRARY_TABLES_OUTPUT";

	/// <summary>
	/// The libraries in the table file: the constant name prefix, the include and the description.
	/// </summary>
	public static IReadOnlyList<(string Name, string Include, string Description)> Libraries { get; } =
	[
		("UniversalCore17", ShaderLibraryTablesTests.UniversalCore, "Core.hlsl of the Universal Render Pipeline 17.0 (Unity 6000.0)"),
		("BuiltInVariables6000", ShaderLibraryTablesTests.BuiltInVariables, "UnityShaderVariables.cginc of Unity 6000.0"),
	];

	[Test]
	[Explicit]
	public async Task WriteShaderLibraryTables()
	{
		string? output = Environment.GetEnvironmentVariable(OutputVariable);
		Skip.When(string.IsNullOrEmpty(output), $"Set {OutputVariable} to the file to write.");
		UnityIncludeResolver resolver = UnityLibrarySources.CreateResolver();
		StringBuilder text = new();
		text.Append("""
			namespace AssetRipper.ShaderDecompiler.Hlsl.Libraries;

			/// <summary>
			/// The tables of the Unity shader libraries the decompiler can include, built from the libraries' sources by the
			/// <c>ShaderLibraryTableGenerator</c> test. Regenerate them instead of editing them.
			/// </summary>
			/// <remarks>
			/// Each layout lists, for Direct3D 11 and no keywords, the global constant buffer and the constant buffers the library
			/// declares with every member at its offset, then its resources and samplers in declaration order. The keywords are
			/// those that change these declarations. The identifiers are the other names the library defines for any graphics
			/// API: functions, types, static constants and macros.
			/// </remarks>
			internal static class ShaderLibraryTables
			{

			""");
		foreach ((string name, string include, string description) in Libraries)
		{
			ShaderLibraryTableBuilder.Table table = ShaderLibraryTableBuilder.Build(include, resolver);
			AppendConstant(text, $"{name}Layout", $"The layout of {description}.", table.Layout.TrimEnd('\n').Split('\n'));
			AppendConstant(text, $"{name}Keywords", $"The keywords that change the declarations of {description}.", Wrap(table.Keywords));
			AppendConstant(text, $"{name}Identifiers", $"The other names {description} defines.", Wrap(table.Identifiers));
		}
		text.Append("}\n");
		await File.WriteAllTextAsync(output!, text.ToString());
		await Assert.That(File.Exists(output!)).IsTrue();
	}

	private static void AppendConstant(StringBuilder text, string name, string summary, IEnumerable<string> lines)
	{
		text.Append("\t/// <summary>\n\t/// ").Append(summary).Append("\n\t/// </summary>\n");
		text.Append("\tpublic const string ").Append(name).Append(" = \"\"\"\n");
		foreach (string line in lines)
		{
			text.Append("\t\t").Append(line).Append('\n');
		}
		text.Append("\t\t\"\"\";\n\n");
	}

	/// <summary>
	/// Joins words with spaces into lines of at most about 120 characters.
	/// </summary>
	public static List<string> Wrap(IEnumerable<string> words)
	{
		List<string> lines = [];
		StringBuilder line = new();
		foreach (string word in words)
		{
			if (line.Length > 0 && line.Length + word.Length + 1 > 120)
			{
				lines.Add(line.ToString());
				line.Clear();
			}
			if (line.Length > 0)
			{
				line.Append(' ');
			}
			line.Append(word);
		}
		if (line.Length > 0)
		{
			lines.Add(line.ToString());
		}
		return lines;
	}
}
