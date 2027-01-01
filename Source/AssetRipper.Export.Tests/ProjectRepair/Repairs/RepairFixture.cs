using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Scripts;
using AssetRipper.Export.UnityProjects.ProjectRepair;
using AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;
using AssetRipper.Export.UnityProjects.ProjectRepair.Loop;
using AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;
using AssetRipper.Export.UnityProjects.ProjectRepair.Sources;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Platforms;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.IO.Files;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.TypeSystem;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using System.Collections.Immutable;
using CilInstruction = AsmResolver.PE.DotNet.Cil.CilInstruction;
using LanguageVersion = Microsoft.CodeAnalysis.CSharp.LanguageVersion;
using MethodDefinition = AsmResolver.DotNet.MethodDefinition;
using TypeDefinition = AsmResolver.DotNet.TypeDefinition;

namespace AssetRipper.Export.Tests.ProjectRepair.Repairs;

/// <summary>
/// A small game whose scripts do not compile in the project, together with a compiler.
/// </summary>
/// <remarks>
/// Real errors have two causes, and a test can have both. The game was compiled with libraries from which the linker removed members, so
/// there is a library as the game has it and the same one as the editor has it. And the assembly of the game has something that C# does not
/// allow, so a test can change it after it was compiled.
/// </remarks>
internal sealed class RepairFixture : IDisposable
{
	private const string AssemblyName = "Assembly-CSharp";
	private const string ScriptFolder = $"Assets/Scripts/{AssemblyName}";
	private const int MaximumRounds = 8;

	private static readonly ImmutableArray<string> CoreFiles =
	[
		typeof(object).Assembly.Location,
		Path.Combine(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "System.Runtime.dll"),
	];
	private static readonly ImmutableArray<MetadataReference> CoreReferences = [.. CoreFiles.Select(file => MetadataReference.CreateFromFile(file))];
	private static readonly CSharpParseOptions Language = new(LanguageVersion.CSharp9);

	private readonly string folder;
	private readonly byte[] game;
	private readonly Dictionary<string, byte[]> gameLibraries;
	private readonly Dictionary<string, byte[]> editorLibraries;
	private readonly (string Name, byte[] Image)? extra;
	private readonly Dictionary<string, OpenedScript> scripts = new(StringComparer.Ordinal);
	private readonly Dictionary<string, string> originals = new(StringComparer.Ordinal);

	private RepairFixture(string folder, byte[] game, Dictionary<string, byte[]> gameLibraries, Dictionary<string, byte[]> editorLibraries, (string Name, byte[] Image)? extra)
	{
		this.extra = extra;
		this.folder = folder;
		this.game = game;
		this.gameLibraries = gameLibraries;
		this.editorLibraries = editorLibraries;
		Files = new ProjectFiles(Path.Combine(folder, "project"), Path.Combine(folder, "work"));
		Context = new RepairContextStub(Files, [AssemblyName], editorLibraries);
	}

	public ProjectFiles Files { get; }
	public RepairContextStub Context { get; }

	/// <summary>
	/// Compiles a game and exports its scripts.
	/// </summary>
	/// <param name="source">The code of the game.</param>
	/// <param name="library">The code of a library <c>UnityEngine.CoreModule</c> as the game has it, or null if there is none.</param>
	/// <param name="editorLibrary">The code of the same library in the editor, or null if it is the same.</param>
	/// <param name="change">Changes the compiled game, or null.</param>
	/// <param name="extra">
	/// The name and the code of another library, or null. The compiler only gets it if a repair has written its name into a file of the project.
	/// </param>
	/// <param name="isMonoGame">Whether the game was built with Mono and not with IL2CPP. The export writes some things in another way then.</param>
	public static RepairFixture Create(string source, string? library = null, string? editorLibrary = null, Action<ModuleDefinition>? change = null, (string Name, string Source)? extra = null, bool isMonoGame = false)
	{
		const string libraryName = "UnityEngine.CoreModule";
		Dictionary<string, byte[]> gameLibraries = new(StringComparer.Ordinal);
		Dictionary<string, byte[]> editorLibraries = new(StringComparer.Ordinal);
		(string Name, byte[] Image)? compiledExtra = null;
		if (extra is { } other)
		{
			compiledExtra = (other.Name, Compile(other.Name, other.Source));
			gameLibraries.Add(other.Name, compiledExtra.Value.Image);
		}
		if (library is not null)
		{
			byte[][] references = [.. gameLibraries.Values];
			gameLibraries.Add(libraryName, Compile(libraryName, library, references));
			editorLibraries.Add(libraryName, Compile(libraryName, editorLibrary ?? library, references));
		}
		byte[] game = Compile(AssemblyName, source, gameLibraries.Values);
		if (change is not null)
		{
			ModuleDefinition module = ModuleDefinition.FromBytes(game);
			change(module);
			using MemoryStream stream = new();
			module.Write(stream);
			game = stream.ToArray();
		}
		string folder = Path.Combine(Path.GetTempPath(), "AssetRipperTests", $"{nameof(RepairFixture)}_{Guid.NewGuid():N}");
		RepairFixture fixture = new(folder, game, gameLibraries, editorLibraries, compiledExtra);
		fixture.Export(isMonoGame);
		return fixture;
	}

	/// <summary>
	/// The errors of the scripts as they are now. Like the real compiler, it only looks into the methods if everything around them is right.
	/// </summary>
	public IReadOnlyList<CompilerMessage> GetErrors()
	{
		CSharpCompilation compilation = CreateCompilation();
		foreach (Func<ImmutableArray<Diagnostic>> step in new Func<ImmutableArray<Diagnostic>>[] { () => compilation.GetParseDiagnostics(), () => compilation.GetDeclarationDiagnostics(), () => compilation.GetDiagnostics() })
		{
			CompilerMessage[] errors = [.. step().Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error).Select(CreateMessage)];
			if (errors.Length > 0)
			{
				return errors;
			}
		}
		return [];
	}

	/// <summary>
	/// The codes of the errors, each one once.
	/// </summary>
	public IEnumerable<string> GetErrorCodes()
	{
		return GetErrors().Select(error => error.Code).Distinct().Order(StringComparer.Ordinal);
	}

	/// <summary>
	/// Repairs the scripts until there are no errors, or until nothing changes any more.
	/// </summary>
	/// <param name="repairs">The repairs, in the order in which they are tried.</param>
	/// <returns>What they changed.</returns>
	public IReadOnlyList<RepairChange> Repair(params IEnumerable<IScriptRepair> repairs)
	{
		List<IScriptRepair> all = [.. repairs];
		List<RepairChange> changes = [];
		int before = -1;
		for (int round = 0; round < MaximumRounds && changes.Count > before && GetErrors() is { Count: > 0 } errors; round++)
		{
			before = changes.Count;
			foreach (IGrouping<string, CompilerMessage> file in errors.GroupBy(error => error.File!))
			{
				OpenedScript script = scripts[file.Key];
				// A change moves nothing until the script is printed again, but it can replace what is at a position.
				(CompilerMessage Message, AstNode Node)[] places = [.. file.Select(message => (message, script.Find(message.Line, message.Column) ?? throw new InvalidOperationException($"Nothing is at {message}")))];
				foreach ((CompilerMessage message, AstNode node) in places)
				{
					RepairPlace place = new(script, message, node, node.AncestorsAndSelf.OfType<EntityDeclaration>().FirstOrDefault(), Context);
					if (all.Where(repair => repair.Handles(message.Code)).Select(repair => repair.TryRepair(place)).FirstOrDefault(change => change is not null) is { } change)
					{
						changes.Add(change);
					}
				}
				Files.WriteText(file.Key, script.Print());
			}
		}
		return changes;
	}
	/// <summary>
	/// Shows every place in a script to a repair that can mean something else for the compiler, like the loop does with a method that compiles to something else than the game has.
	/// </summary>
	public IReadOnlyList<RepairChange> Clarify(string file, IScriptRepair repair)
	{
		OpenedScript script = scripts[$"{ScriptFolder}/{file}"];
		List<RepairChange> changes = [];
		foreach (AstNode node in script.Tree.Descendants.Where(RepairLoop.CanBeUnderstoodInAnotherWay).ToList())
		{
			CompilerMessage message = new(script.RelativePath, node.StartLocation.Line, node.StartLocation.Column, CompilerMessage.NoError, "");
			if (repair.TryRepair(new RepairPlace(script, message, node, node.Ancestors.OfType<EntityDeclaration>().First(), Context)) is { } change)
			{
				changes.Add(change);
			}
		}
		Files.WriteText(script.RelativePath, script.Print());
		return changes;
	}


	/// <summary>
	/// Changes how a script is written before it is repaired, for forms that the decompiler only writes for some code of a real game.
	/// </summary>
	/// <param name="file">The file in the folder of the assembly.</param>
	/// <param name="change">Changes the script.</param>
	public void Rewrite(string file, Action<ICSharpCode.Decompiler.CSharp.Syntax.SyntaxTree> change)
	{
		OpenedScript script = scripts[$"{ScriptFolder}/{file}"];
		change(script.Tree);
		originals[script.RelativePath] = script.Print();
	}

	/// <summary>
	/// Tries a repair with a message that a test has made up.
	/// </summary>
	/// <param name="repair">The repair.</param>
	/// <param name="message">The message. Its position does not matter.</param>
	/// <param name="text">What is at the error. The first place with this text is meant.</param>
	/// <param name="file">The file in the folder of the assembly.</param>
	public RepairChange? Try(IScriptRepair repair, CompilerMessage message, string text, string file = "Door.cs")
	{
		OpenedScript script = scripts[$"{ScriptFolder}/{file}"];
		string whole = script.Text.ReplaceLineEndings("\n");
		string before = whole[..whole.IndexOf(text, StringComparison.Ordinal)];
		int line = before.Count(letter => letter == '\n') + 1;
		int column = before.Length - before.LastIndexOf('\n');
		AstNode node = script.Find(line, column)!;
		RepairChange? change = repair.TryRepair(new RepairPlace(script, message with { File = script.RelativePath, Line = line, Column = column }, node, node.AncestorsAndSelf.OfType<EntityDeclaration>().FirstOrDefault(), Context));
		script.Print();
		return change;
	}

	/// <summary>
	/// The text of a script as it is now.
	/// </summary>
	/// <param name="file">The file in the folder of the assembly, such as <c>Door.cs</c>.</param>
	public string Read(string file)
	{
		return scripts[$"{ScriptFolder}/{file}"].Text;
	}

	/// <summary>
	/// The lines that a script had before the repair and has no longer, without the spaces around them.
	/// </summary>
	public IReadOnlyList<string> GetRemovedLines(string file)
	{
		return Subtract(originals[$"{ScriptFolder}/{file}"], Read(file));
	}

	/// <summary>
	/// The lines that a script has since the repair, without the spaces around them.
	/// </summary>
	public IReadOnlyList<string> GetAddedLines(string file)
	{
		return Subtract(Read(file), originals[$"{ScriptFolder}/{file}"]);
	}

	/// <summary>
	/// Compares the methods of the game with those that the compiler makes of the repaired scripts.
	/// </summary>
	/// <param name="removeStart">Removes from a new constructor what the repair has announced, or null.</param>
	/// <returns>The methods that are not certainly the same, with the reason.</returns>
	public IReadOnlyList<string> GetDifferentMethods(Action<CilMethodBody>? removeStart = null)
	{
		using MemoryStream stream = new();
		EmitResult result = CreateCompilation().Emit(stream);
		if (!result.Success)
		{
			throw new InvalidOperationException(string.Join('\n', result.Diagnostics));
		}
		(ManagedModel before, ModuleDefinition module) = Load(game, gameLibraries.Values);
		(ManagedModel after, _) = Load(stream.ToArray(), GetProjectLibraries());
		MemberMap map = new(after);
		BodyComparer comparer = new(before, after);
		List<string> different = [];
		foreach (MethodDefinition method in module.GetAllTypes().SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null))
		{
			ManagedMethod managed = before.GetManagedMethod(method);
			if (map.Find(managed)?.Definition.CilMethodBody is not { } body)
			{
				different.Add($"{method.FullName}: missing");
				continue;
			}
			if (method.IsConstructor && !method.IsStatic)
			{
				removeStart?.Invoke(body);
			}
			BodyComparison comparison = comparer.Compare(managed, method.CilMethodBody!, body, out string? detail);
			if (comparison is not (BodyComparison.Identical or BodyComparison.Equivalent))
			{
				different.Add($"{method.FullName}: {comparison}: {detail}\n{string.Join('\n', method.CilMethodBody!.Instructions)}\n--\n{string.Join('\n', body.Instructions)}");
			}
		}
		return different;
	}

	/// <summary>
	/// Removes what <c>: this()</c> adds to a constructor of a structure.
	/// </summary>
	public static void RemoveClearing(CilMethodBody body)
	{
		if (body.Instructions is [{ OpCode.Code: CilCode.Ldarg_0 }, { OpCode.Code: CilCode.Initobj }, ..])
		{
			body.Instructions.RemoveRange(0, 2);
		}
	}

	/// <summary>
	/// Removes the first call of a constructor together with its arguments, which are all constants. The first values of the fields come
	/// before it.
	/// </summary>
	public static void RemoveBaseCall(CilMethodBody body)
	{
		List<CilInstruction> code = [.. body.Instructions];
		int call = code.FindIndex(instruction => instruction.OpCode.Code is CilCode.Call);
		if (call >= 0)
		{
			int start = code.FindLastIndex(call, instruction => instruction.OpCode.Code is CilCode.Ldarg_0);
			body.Instructions.RemoveRange(start, call - start + 1);
		}
	}

	/// <summary>
	/// Finds a type of the game by its name.
	/// </summary>
	public static TypeDefinition FindType(ModuleDefinition module, string name)
	{
		return module.GetAllTypes().Single(type => type.Name == name);
	}

	/// <summary>
	/// Finds a method of the game by the names of its type and itself.
	/// </summary>
	public static MethodDefinition FindMethod(ModuleDefinition module, string type, string name)
	{
		return FindType(module, type).Methods.Single(method => method.Name == name);
	}

	/// <summary>
	/// Removes the first call of a constructor, as if the native compiler had put its code into the caller.
	/// </summary>
	public static void RemoveConstructorCall(MethodDefinition constructor)
	{
		CilInstructionCollection code = constructor.CilMethodBody!.Instructions;
		int call = code.ToList().FindIndex(instruction => instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: ".ctor" } });
		int start = call;
		while (code[start].OpCode.Code is not CilCode.Ldarg_0)
		{
			start--;
		}
		code.RemoveRange(start, call - start + 1);
	}

	public void Dispose()
	{
		if (Directory.Exists(folder))
		{
			Directory.Delete(folder, true);
		}
	}

	private void Export(bool isMonoGame)
	{
		MonoManager manager = CreateManager(gameLibraries, game);
		ScriptDecompiler decompiler = new(manager);
		decompiler.ScriptContentLevel = ScriptContentLevel.Level3;
		decompiler.ScriptingBackend = isMonoGame ? ScriptingBackend.Mono : ScriptingBackend.IL2Cpp;
		decompiler.LanguageVersion = ICSharpCode.Decompiler.CSharp.LanguageVersion.CSharp9_0;
		decompiler.IsDecompiledAssembly = name => name == AssemblyName;
		string target = Path.Combine(Files.ProjectPath, ScriptFolder.Replace('/', Path.DirectorySeparatorChar));
		Directory.CreateDirectory(target);
		AssemblyDefinition assembly = manager.GetAssemblies().Single(a => a.Name == AssemblyName);
		decompiler.DecompileWholeProject(assembly, target, LocalFileSystem.Instance);
		foreach (string path in Directory.EnumerateFiles(target, "*.cs", SearchOption.AllDirectories))
		{
			string file = Path.GetRelativePath(target, path).Replace(Path.DirectorySeparatorChar, '/');
			if (decompiler.OpenFile(assembly, file, $"{ScriptFolder}/{file}") is { } script)
			{
				scripts.Add(script.RelativePath, script);
				originals.Add(script.RelativePath, script.Text);
			}
		}
	}

	/// <summary>
	/// Loads assemblies like a game.
	/// </summary>
	internal static MonoManager CreateManager(Dictionary<string, byte[]> libraries, byte[]? game)
	{
		MonoManager manager = new(_ => { });
		manager.Initialize(new MixedGameStructure([], LocalFileSystem.Instance));
		foreach (string file in CoreFiles)
		{
			manager.Load(file, LocalFileSystem.Instance);
		}
		foreach ((string name, byte[] image) in libraries)
		{
			manager.Read(new MemoryStream(image), $"{name}.dll");
		}
		if (game is not null)
		{
			manager.Read(new MemoryStream(game), $"{AssemblyName}.dll");
		}
		return manager;
	}

	private static byte[] Compile(string name, string source, params IEnumerable<byte[]> libraries)
	{
		using MemoryStream stream = new();
		EmitResult result = CreateCompilation(name, [CSharpSyntaxTree.ParseText(source, Language)], libraries).Emit(stream);
		return result.Success ? stream.ToArray() : throw new InvalidOperationException(string.Join('\n', result.Diagnostics.Where(d => d.Severity is DiagnosticSeverity.Error)));
	}

	private CSharpCompilation CreateCompilation()
	{
		return CreateCompilation(AssemblyName, scripts.Values.Select(script => CSharpSyntaxTree.ParseText(script.Text, Language, script.RelativePath)), GetProjectLibraries());
	}

	private IEnumerable<byte[]> GetProjectLibraries()
	{
		return extra is { } other && Files.Changed.Where(file => !file.EndsWith(".cs", StringComparison.Ordinal)).Any(file => IsNamed(Files.ReadText(file), other.Name))
			? editorLibraries.Values.Append(other.Image)
			: editorLibraries.Values;
	}

	/// <summary>
	/// The manifest names a module like <c>com.unity.modules.physics</c>, and the library is <c>UnityEngine.PhysicsModule</c>.
	/// </summary>
	private static bool IsNamed(string text, string library)
	{
		return text.Contains(library, StringComparison.Ordinal)
			|| library.EndsWith("Module", StringComparison.Ordinal) && text.Contains($".{library["UnityEngine.".Length..^"Module".Length]}", StringComparison.OrdinalIgnoreCase);
	}

	private static CSharpCompilation CreateCompilation(string name, IEnumerable<Microsoft.CodeAnalysis.SyntaxTree> trees, IEnumerable<byte[]> libraries)
	{
		CSharpCompilationOptions options = new(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: true, concurrentBuild: false);
		return CSharpCompilation.Create(name, trees, CoreReferences.Concat(libraries.Select(library => MetadataReference.CreateFromImage(library))), options);
	}

	private static CompilerMessage CreateMessage(Diagnostic diagnostic)
	{
		FileLinePositionSpan span = diagnostic.Location.GetLineSpan();
		return new CompilerMessage(span.Path, span.StartLinePosition.Line + 1, span.StartLinePosition.Character + 1, diagnostic.Id, diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
	}

	private static (ManagedModel Model, ModuleDefinition Module) Load(byte[] game, IEnumerable<byte[]> libraries)
	{
		AssemblyDefinition core = AssemblyDefinition.FromFile(CoreFiles[0], createRuntimeContext: false);
		RuntimeContext context = new(DotNetRuntimeInfo.NetCoreApp(11, 0), (bool?)null, core);
		context.AddAssembly(core);
		foreach (byte[] library in libraries)
		{
			context.AddAssembly(AssemblyDefinition.FromBytes(library, createRuntimeContext: false));
		}
		AssemblyDefinition assembly = AssemblyDefinition.FromBytes(game, createRuntimeContext: false);
		context.AddAssembly(assembly);
		return (new ManagedModel(context), assembly.ManifestModule!);
	}

	private static List<string> Subtract(string text, string other)
	{
		List<string> lines = [.. text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)];
		foreach (string line in other.Split('\n').Select(line => line.Trim()))
		{
			lines.Remove(line);
		}
		return lines;
	}
}
