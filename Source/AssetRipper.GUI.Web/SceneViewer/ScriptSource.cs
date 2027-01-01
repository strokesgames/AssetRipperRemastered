using AsmResolver.DotNet;
using AssetRipper.Export.Configuration;
using AssetRipper.Export.UnityProjects.Scripts;
using AssetRipper.GUI.Web.ExportJobs;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_115;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.GUI.Web.SceneViewer;

/// <summary>
/// The C# code of single scripts.
/// </summary>
/// <remarks>
/// Preparing an assembly takes a lot of time and memory, showing a class of it does not. So the last assembly stays prepared, and only that one.
/// </remarks>
internal sealed class ScriptSource
{
	private const string Newline = "\n";

	private readonly IAssemblyManager manager;
	private readonly FullConfiguration settings;
	private readonly ScriptAssemblies assemblies;
	/// <summary>
	/// The decompiler can only do one thing at a time.
	/// </summary>
	private readonly Lock gate = new();
	private CSharpDecompiler? decompiler;
	/// <summary>
	/// The assembly that <see cref="decompiler"/> is for.
	/// </summary>
	private PEFile? file;

	/// <param name="manager">The assemblies of the game.</param>
	public ScriptSource(IAssemblyManager manager) : this(manager, GameFileLoader.Settings, ExportJobRunner.Shared.TryRunWhileIdle)
	{
	}

	/// <param name="manager">The assemblies of the game.</param>
	/// <param name="settings">The settings that the game was loaded with. They cannot change while it is loaded.</param>
	/// <param name="tryRunWhileIdle">Runs an action while no export can run, or returns false when one is running.</param>
	internal ScriptSource(IAssemblyManager manager, FullConfiguration settings, Func<Action, bool> tryRunWhileIdle)
	{
		this.manager = manager;
		this.settings = settings;
		assemblies = new ScriptAssemblies(manager, tryRunWhileIdle);
	}

	/// <summary>
	/// Gets the code of the class of a script. The first one of an assembly can take half a minute.
	/// </summary>
	public ScriptSourceResult Get(IMonoScript script)
	{
		string name = AssetLinks.Shorten(script.GetFullName());
		string assemblyName = script.GetAssemblyNameFixed();
		try
		{
			if (!manager.IsSet)
			{
				return new(ScriptSourceState.Failed, "The scripts of this game are not loaded.");
			}
			if (FindType(manager, script) is not { } type)
			{
				return new(ScriptSourceState.Failed, $"The class {name} is not in {assemblyName}.");
			}
			lock (gate)
			{
				string code = GetDecompiler(type, script.Collection.Version).DecompileTypeAsString(GetTypeName(type));
				return new(ScriptSourceState.Found, (GetNote() + code).ReplaceLineEndings(Newline));
			}
		}
		catch (ScriptsBusyException)
		{
			return new(ScriptSourceState.Busy, "The code can be shown when the export is finished.");
		}
		catch (Exception ex)
		{
			Logger.Error(LogCategory.General, $"The code of {name} in {assemblyName} could not be made", ex);
			return new(ScriptSourceState.Failed, $"The code of {name} could not be made: {ex.Message.ReplaceLineEndings(" ")}");
		}
	}

	/// <summary>
	/// Finds the class of a script.
	/// </summary>
	/// <param name="manager">The assemblies of the game.</param>
	/// <param name="script">The script. The class can be in another one, then its name has a slash.</param>
	/// <returns>The class, or null when the game does not have it.</returns>
	public static TypeDefinition? FindType(IAssemblyManager manager, IMonoScript script)
	{
		string assemblyName = script.GetAssemblyNameFixed();
		if (assemblyName.Length == 0 || script.ClassName_R.IsEmpty)
		{
			return null;
		}
		// The usual identifier of a script has lost the names of the classes around it.
		ScriptIdentifier identifier = new(assemblyName, script.Namespace, script.ClassName_R);
		// Classes are read when somebody asks for them. Other requests do that with the same lock.
		lock (manager)
		{
			return manager.IsPresent(identifier) ? manager.GetTypeDefinition(identifier) : null;
		}
	}

	private CSharpDecompiler GetDecompiler(TypeDefinition type, UnityVersion version)
	{
		string assemblyName = type.DeclaringModule?.Assembly?.Name?.ToString() ?? throw new InvalidOperationException("The class belongs to no assembly.");
		PEFile wanted = assemblies.Get(assemblyName) ?? throw new FileNotFoundException($"The assembly {assemblyName} is not in the game.");
		if (decompiler is null || file != wanted)
		{
			// Two at the same time could be too much, so the old one goes first.
			decompiler = null;
			file = null;
			DecompilerSettings decompilerSettings = new();
			decompilerSettings.SetLanguageVersion(settings.ExportSettings.ScriptLanguageVersion.ToCSharpLanguageVersion(version));
			decompilerSettings.AlwaysShowEnumMemberValues = true;
			bool isRecovered = RecoveredCodeStyle.IsNeeded(settings.ImportSettings.ScriptContentLevel, manager.ScriptingBackend);
			if (isRecovered)
			{
				RecoveredCodeStyle.Apply(decompilerSettings);
			}
			decompiler = new CSharpDecompiler(wanted, assemblies, decompilerSettings);
			if (isRecovered)
			{
				RecoveredCodeStyle.AddTransforms(decompiler);
			}
			file = wanted;
		}
		return decompiler;
	}

	private static FullTypeName GetTypeName(TypeDefinition type)
	{
		string name = ReflectionHelper.SplitTypeParameterCountFromReflectionName(type.Name?.ToString() ?? "", out int parameters);
		return type.DeclaringType is { } outer
			? GetTypeName(outer).NestedType(name, parameters)
			: new FullTypeName(new TopLevelTypeName(type.Namespace?.ToString() ?? "", name, parameters));
	}

	/// <summary>
	/// Says when the methods are empty, because the code looks as if the game had them like that.
	/// </summary>
	private string GetNote()
	{
		ScriptContentLevel level = settings.ImportSettings.ScriptContentLevel;
		if (manager.ScriptingBackend == ScriptingBackend.IL2Cpp)
		{
			return level == ScriptContentLevel.Level3
				? "// This game has native code. Methods that could not be recovered from it are empty or return a default value.\n"
				: "// This game has native code, so the methods are empty or return a default value.\n";
		}
		return level == ScriptContentLevel.Level1
			? "// The methods are empty or return a default value because of the script content level in the settings.\n"
			: "";
	}
}

/// <summary>
/// The answer of <see cref="ScriptSource"/>.
/// </summary>
/// <param name="State">Whether <paramref name="Text"/> is the code.</param>
/// <param name="Text">The code, or a sentence that says why there is none.</param>
internal readonly record struct ScriptSourceResult(ScriptSourceState State, string Text);

/// <summary>
/// The outcome of a question for the code of a script.
/// </summary>
internal enum ScriptSourceState
{
	/// <summary>
	/// The code is there.
	/// </summary>
	Found,
	/// <summary>
	/// An export runs, and the assemblies cannot be read beside it.
	/// </summary>
	Busy,
	/// <summary>
	/// There is no code.
	/// </summary>
	Failed,
}
