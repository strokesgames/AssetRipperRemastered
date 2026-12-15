namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// How an entry function is declared and how its signature maps to the register variables of the body.
/// </summary>
/// <param name="Declaration">The function declaration line, such as <c>v2f vert(appdata v)</c>.</param>
/// <param name="ReturnType">The struct the function returns.</param>
/// <param name="Prologue">Statements that declare and fill the input and output register variables.</param>
/// <param name="Epilogue">Statements that copy the output register variables into the returned struct <c>o</c>.</param>
/// <param name="InputAttributes">Where each input register component comes from, for the functions that take an input
/// attribute itself (see <see cref="Usil.UsilIntrinsic.ReadsInputAttribute"/>): the member expression, the component of the
/// member and the member's width. Null when the function has no such inputs.</param>
internal sealed record class HlslFunctionInterface(string Declaration, string ReturnType, IReadOnlyList<string> Prologue, IReadOnlyList<string> Epilogue,
	IReadOnlyDictionary<(int Register, int Component), (string Expression, int Component, int Width)>? InputAttributes = null);
