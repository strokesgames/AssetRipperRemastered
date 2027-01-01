namespace AssetRipper.Export.UnityProjects.ProjectRepair.Compilation;

/// <summary>
/// An error from the compiler.
/// </summary>
/// <param name="File">The file, relative to the project, or null if the error does not belong to one.</param>
/// <param name="Line">The line, starting at 1, or 0 without a file.</param>
/// <param name="Column">The column, starting at 1, or 0 without a file.</param>
/// <param name="Code">The code, such as <c>CS0103</c>, or <see cref="NoError"/>.</param>
/// <param name="Text">The message in English.</param>
internal sealed record CompilerMessage(string? File, int Line, int Column, string Code, string Text)
{
	/// <summary>
	/// The code for a method that compiles, but does something else than the one of the game. No compiler writes this.
	/// </summary>
	public const string NoError = "";
}
