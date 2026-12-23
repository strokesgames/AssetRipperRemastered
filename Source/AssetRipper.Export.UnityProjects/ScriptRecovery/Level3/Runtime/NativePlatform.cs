namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// The worlds that code comes from, which differ in the processor, the calling convention, the unwind information and the compiler.
/// </summary>
internal enum NativePlatform
{
	/// <summary>A PE image for x86-64 built with MSVC: the Microsoft calling convention and <c>.pdata</c> with <c>.xdata</c>.</summary>
	Windows,
	/// <summary>An ELF image for x86-64 built with Clang: the System V calling convention and <c>.eh_frame</c>.</summary>
	SystemV,
	/// <summary>An ELF image for ARM64 built with Clang: its own calling convention and <c>.eh_frame</c>.</summary>
	Arm64,
}
