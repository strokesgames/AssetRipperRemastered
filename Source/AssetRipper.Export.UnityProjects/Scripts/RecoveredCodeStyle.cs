using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// How the decompiler has to write the code of methods that Level 3 recovered from machine code.
/// </summary>
/// <remarks>
/// The C# of a script is made in more than one place, and a recovered method has to look the same in all of them. Without this, a changed
/// sign becomes a subtraction from zero, and a call can lose arguments that decide which method it means.
/// </remarks>
public static class RecoveredCodeStyle
{
	/// <summary>
	/// Whether the assemblies of a game have recovered methods.
	/// </summary>
	public static bool IsNeeded(ScriptContentLevel level, ScriptingBackend backend)
	{
		return level is ScriptContentLevel.Level3 && backend is ScriptingBackend.IL2Cpp;
	}

	/// <summary>
	/// Makes the decompiler write every argument of a call.
	/// </summary>
	/// <remarks>
	/// Without the arguments that equal the default values, a call can fit two overloads, and -0 would become 0.
	/// </remarks>
	public static void Apply(DecompilerSettings settings)
	{
		settings.OptionalArguments = false;
	}

	/// <summary>
	/// Adds the corrections of the syntax tree.
	/// </summary>
	public static void AddTransforms(CSharpDecompiler decompiler)
	{
		decompiler.AstTransforms.Add(new StrippedNameTransform());
		decompiler.AstTransforms.Add(new NegatedNumberTransform());
		decompiler.AstTransforms.Add(new OperatorArgumentTransform());
		decompiler.AstTransforms.Add(new CreateInstanceTransform());
		decompiler.AstTransforms.Add(new IteratorReferenceTransform());
	}
}
