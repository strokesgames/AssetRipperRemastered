namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The two worlds of x86-64 code, which differ in the calling convention, the unwind information and the compiler.
/// </summary>
internal enum NativePlatform
{
	/// <summary>A PE image built with MSVC: the Microsoft calling convention and <c>.pdata</c> with <c>.xdata</c>.</summary>
	Windows,
	/// <summary>An ELF image built with Clang: the System V calling convention and <c>.eh_frame</c>.</summary>
	SystemV,
}
