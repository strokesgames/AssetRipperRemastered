using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

namespace AssetRipper.Export.Tests.ProjectRepair.Compilation;

/// <summary>
/// Tests <see cref="CompilerMessageParser"/> with lines of the compiler and of the log of Unity.
/// </summary>
internal class CompilerMessageParserTests
{
	private const string Folder = "C:/project/";

	[Test]
	public async Task LinesOfTheCompilerAreRead()
	{
		const string Output = """
			C:/project/Assets/Scripts/Assembly-CSharp/Game/Door.cs(12,5): error CS0103: The name 'Foo' does not exist in the current context
			C:/project/Assets/Scripts/A (1,2)/List[T](3).cs(210,17): error CS1503: Argument 1: cannot convert from 'method group' to 'Action<int, string>'
			C:/project/Assets/Scripts/Assembly-CSharp/Game/Door.cs(13,1): warning CS0169: The field 'Door.error CS0001: x' is never used
			C:/other/Generated.cs(1,1): error CS0101: The namespace '<global namespace>' already contains a definition for 'Generated'
			error CS0006: Metadata file 'Missing.dll' could not be found
			Compilation failed: 4 error(s), 1 warnings
			""";

		IReadOnlyList<CompilerMessage> messages = CompilerMessageParser.Parse(Output, GetRelativePath);

		using (Assert.Multiple())
		{
			await Assert.That(messages.Count).IsEqualTo(4);
			await Assert.That(messages[0]).IsEqualTo(new CompilerMessage("Assets/Scripts/Assembly-CSharp/Game/Door.cs", 12, 5, "CS0103", "The name 'Foo' does not exist in the current context"));
			await Assert.That(messages[1]).IsEqualTo(new CompilerMessage("Assets/Scripts/A (1,2)/List[T](3).cs", 210, 17, "CS1503", "Argument 1: cannot convert from 'method group' to 'Action<int, string>'"));
			await Assert.That(messages[2]).IsEqualTo(new CompilerMessage(null, 0, 0, "CS0101", "The namespace '<global namespace>' already contains a definition for 'Generated'"));
			await Assert.That(messages[3]).IsEqualTo(new CompilerMessage(null, 0, 0, "CS0006", "Metadata file 'Missing.dll' could not be found"));
		}
	}

	/// <summary>
	/// Unity writes every error more than once.
	/// </summary>
	[Test]
	public async Task LinesOfUnityAreReadOnce()
	{
		const string Error = @"Assets\Scripts\Assembly-CSharp\Fusion\CodeGen\ReaderWriter-System_Int32.cs(12,21): error CS0227: Unsafe code may only appear if compiling with /unsafe";
		const string Output = $"""
			[ScriptCompilation] Requested script compilation because: Assembly Definition File(s) changed
			{Error}

			## Script Compilation Error for: Csc Library/Bee/artifacts/1900b0aE.dag/Assembly-CSharp.dll (+2 others)
			## Output:
			{Error}
			AssetDatabase: script compilation time: 11.383271s
			Scripts have compiler errors.
			""";

		IReadOnlyList<CompilerMessage> messages = CompilerMessageParser.Parse(Output.ReplaceLineEndings("\r\n"), path => path.Replace('\\', '/'));

		await Assert.That(messages).IsEquivalentTo([new CompilerMessage("Assets/Scripts/Assembly-CSharp/Fusion/CodeGen/ReaderWriter-System_Int32.cs", 12, 21, "CS0227", "Unsafe code may only appear if compiling with /unsafe")]);
	}

	[Test]
	[Arguments("")]
	[Arguments("error")]
	[Arguments("The error CS0103 is not here")]
	[Arguments("Assets/Door.cs(1,2): warning CS0103: text")]
	[Arguments("Assets/Door.cs(1): error : text")]
	public async Task OtherLinesAreNoErrors(string line)
	{
		await Assert.That(CompilerMessageParser.Parse(line, path => path)).IsEmpty();
	}

	private static string? GetRelativePath(string path)
	{
		return path.StartsWith(Folder, StringComparison.Ordinal) ? path[Folder.Length..] : null;
	}
}
