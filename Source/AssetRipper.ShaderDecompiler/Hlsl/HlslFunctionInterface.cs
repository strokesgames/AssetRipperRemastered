namespace AssetRipper.ShaderDecompiler.Hlsl;

/// <summary>
/// How an entry function is declared and how its signature maps to the register variables of the body.
/// </summary>
/// <param name="Declaration">The function declaration line, such as <c>v2f vert(appdata v)</c>.</param>
/// <param name="ReturnType">The struct the function returns.</param>
/// <param name="Prologue">Statements that declare and fill the input and output register variables.</param>
/// <param name="Epilogue">Statements that copy the output register variables into the returned struct <c>o</c>.</param>
internal sealed record class HlslFunctionInterface(string Declaration, string ReturnType, IReadOnlyList<string> Prologue, IReadOnlyList<string> Epilogue);
