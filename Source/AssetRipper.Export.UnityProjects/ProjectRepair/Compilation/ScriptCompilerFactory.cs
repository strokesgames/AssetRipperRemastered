using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Creates the compiler for a project.
/// </summary>
internal static class ScriptCompilerFactory
{
	/// <param name="editor">The Unity editor whose compiler and libraries are used.</param>
	/// <param name="files">The project.</param>
	/// <param name="gameAssemblies">The folder with all assemblies of the game from before the repair.</param>
	/// <exception cref="ScriptCompilerException">The editor has no compiler any more.</exception>
	public static IScriptCompiler Create(UnityEditorInstallation editor, ProjectFiles files, string gameAssemblies)
	{
		EditorLayout layout = EditorLayout.Open(editor.Folder, editor.Version) ?? throw new ScriptCompilerException($"The C# compiler of Unity {editor.Version} was not found.");
		return new ScriptCompiler(editor, files, gameAssemblies, new CompilerProgram(layout).Run);
	}
}
