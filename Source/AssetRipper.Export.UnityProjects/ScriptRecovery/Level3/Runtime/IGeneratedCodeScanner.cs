using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// Counts what generated code does with the runtime, one method after the other. It is not safe to share between threads.
/// </summary>
internal interface IGeneratedCodeScanner
{
	/// <summary>
	/// The numbers so far.
	/// </summary>
	GeneratedCodeCounts Counts { get; }

	/// <summary>
	/// Reads one method.
	/// </summary>
	/// <param name="start">The address of its first instruction.</param>
	/// <param name="maximumLength">The number of bytes after which something else begins.</param>
	/// <param name="methodInfo">The register that certainly has the method's own <c>MethodInfo</c>, or null.</param>
	void Scan(ulong start, int maximumLength, NativeRegister? methodInfo);
}
