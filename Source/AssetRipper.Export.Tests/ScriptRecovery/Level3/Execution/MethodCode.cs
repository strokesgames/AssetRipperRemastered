namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Execution;

/// <summary>
/// What an <see cref="ExecutableModule"/> knows about the code of a method.
/// </summary>
/// <param name="FirstBlock">The number of its first block.</param>
/// <param name="Blocks">Where the blocks start.</param>
/// <param name="Hints">The constants in it.</param>
/// <param name="StaticFields">The static fields of the module that it uses, each with its type.</param>
/// <param name="Callees">The methods of the module that it calls.</param>
/// <param name="HasPointers">Whether it uses memory that no object owns.</param>
internal sealed record MethodCode(int FirstBlock, IReadOnlyList<int> Blocks, ValueHints Hints, IReadOnlyList<string> StaticFields, IReadOnlyList<(string Type, int Index)> Callees, bool HasPointers);
