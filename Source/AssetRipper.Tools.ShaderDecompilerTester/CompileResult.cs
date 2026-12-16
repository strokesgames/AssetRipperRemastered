using AssetRipper.ShaderDecompiler.Validation;

namespace AssetRipper.Tools.ShaderDecompilerTester;

/// <summary>
/// The D3DCompile result of one entry point of one variant.
/// </summary>
/// <param name="Stage">vertex or fragment.</param>
/// <param name="Profile">The target profile.</param>
/// <param name="Success">Whether it compiled.</param>
/// <param name="Messages">The compiler output.</param>
/// <param name="Match">How closely the compiled program matches the original, or null when it was not compared.</param>
/// <param name="Compiler">The compiler: FXC (D3DCompile), or DXC for stages whose original program is DXIL.</param>
internal sealed record class CompileResult(string Stage, string Profile, bool Success, string Messages, ProgramMatch? Match, string Compiler = "FXC")
{
	/// <summary>
	/// The distinct error codes (such as X3004) in the messages.
	/// </summary>
	public IEnumerable<string> ErrorCodes => System.Text.RegularExpressions.Regex.Matches(Messages, @"error (X\d{4})")
		.Select(m => m.Groups[1].Value)
		.Distinct(StringComparer.Ordinal);

	/// <summary>
	/// The constant buffers of the compiled program that the SRP Batcher check reads, see <see cref="SrpBatcherCheck.KeepRelevant"/>.
	/// </summary>
	public IReadOnlyList<ReflectedConstantBuffer> Buffers { get; set; } = [];
}
