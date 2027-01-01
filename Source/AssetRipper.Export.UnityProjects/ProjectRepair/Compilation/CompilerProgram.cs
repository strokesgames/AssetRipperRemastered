using AssetRipper.Export.UnityProjects.ProjectRepair.Editors;
using System.ComponentModel;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// Starts the C# compiler of a Unity editor.
/// </summary>
/// <remarks>
/// There is one process per assembly. The server of the compiler would save less than a second each and stay behind afterwards.
/// </remarks>
/// <param name="layout">The editor.</param>
internal sealed class CompilerProgram(EditorLayout layout)
{
	/// <summary>
	/// Compiles one assembly.
	/// </summary>
	/// <param name="responseFile">The path of the file with the arguments.</param>
	/// <param name="token">Ends the compiler when it is cancelled.</param>
	/// <returns>The exit code and the messages.</returns>
	/// <exception cref="ScriptCompilerException">The compiler could not be started.</exception>
	/// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
	public ToolResult Run(string responseFile, CancellationToken token)
	{
		string[] arguments = [CompilerArguments.NoDefaultResponseFile, $"@{responseFile}"];
		(string program, string[] all) = layout.Runtime is null ? (layout.Compiler, arguments) : (layout.Runtime, (string[])[layout.Compiler, .. arguments]);
		try
		{
			// All paths are absolute. Windows does not start a program in a folder whose path has more than about 250 letters, which that of a project can have.
			return ToolProcess.Run(program, all, Path.GetDirectoryName(layout.Compiler)!, token);
		}
		catch (Win32Exception exception)
		{
			throw new ScriptCompilerException($"The C# compiler of Unity {layout.Installation.Version} could not be started: {exception.Message}", exception);
		}
	}
}
