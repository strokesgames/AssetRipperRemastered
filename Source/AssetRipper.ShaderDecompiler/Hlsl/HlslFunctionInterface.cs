using AssetRipper.ShaderDecompiler.Hlsl.Naming;

namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// How an entry function is declared and how its signature maps to the register variables of the body.
/// </summary>
/// <param name="Declaration">The function declaration line, such as <c>v2f vert(appdata v)</c>.</param>
/// <param name="ReturnType">The struct the function returns.</param>
/// <param name="Prologue">Statements that declare and fill the input and output register variables.</param>
/// <param name="Epilogue">Statements that copy the output register variables into the returned struct <c>o</c>.</param>
/// <param name="ReturnStatement">The statement a return becomes after the epilogue; <c>return;</c> for functions without a result.</param>
/// <param name="Streams">The geometry shader output streams that emit and cut instructions write to, or null.</param>
/// <param name="InputAttributes">Where each input register component comes from, for the functions that take an input
/// attribute itself (see <see cref="Usil.UsilIntrinsic.ReadsInputAttribute"/>): the member expression, the component of the
/// member and the member's width. Null when the function has no such inputs.</param>
/// <param name="Naming">The readable names of the function's variables (see <see cref="HlslFunctionNaming"/>), or null
/// to write the program's own locals and register names.</param>
/// <remarks>
/// When <paramref name="ReturnType"/> is empty or <c>void</c>, the function has no result struct and <c>o</c> is not declared.
/// </remarks>
internal sealed record class HlslFunctionInterface(
	string Declaration,
	string ReturnType,
	IReadOnlyList<string> Prologue,
	IReadOnlyList<string> Epilogue,
	string ReturnStatement = "return o;",
	IReadOnlyList<HlslStreamOutput>? Streams = null,
	IReadOnlyDictionary<(int Register, int Component), (string Expression, int Component, int Width)>? InputAttributes = null,
	HlslFunctionNaming? Naming = null);

/// <summary>
/// How a geometry shader writes to one output stream.
/// </summary>
/// <param name="Index">The stream index.</param>
/// <param name="EmitStatements">The statements that emit the output registers as one vertex.</param>
/// <param name="CutStatement">The statement that ends the current strip.</param>
internal sealed record class HlslStreamOutput(int Index, IReadOnlyList<string> EmitStatements, string CutStatement);
