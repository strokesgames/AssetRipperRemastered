namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// How much work the engine puts into one method before it gives up.
/// </summary>
/// <remarks>
/// Every limit counts work. None is a time limit, because the same game must give the same bodies on every machine.
/// </remarks>
/// <param name="CodeBytes">The number of code bytes of a method.</param>
/// <param name="Instructions">The number of decoded instructions of a method.</param>
/// <param name="Terms">The number of different terms of a method.</param>
/// <param name="TermDepth">The nesting depth of a term. It also bounds the recursion of everything that walks terms.</param>
/// <param name="TermWork">The number of term constructions and of their operands, counting those that return an existing term.</param>
/// <param name="Passes">The number of passes over the blocks until the lifter's facts are stable.</param>
/// <param name="Guards">The number of metadata guards and proven conditions the lifter resolves.</param>
/// <param name="Instances">The number of instances of a generic method with machine code of their own.</param>
internal sealed record EngineLimits(int CodeBytes, int Instructions, int Terms, int TermDepth, int TermWork, int Passes, int Guards, int Instances)
{
	/// <summary>
	/// The limits used for a game.
	/// </summary>
	public static EngineLimits Default { get; } = new(16384, 6000, 60000, 400, 2000000, 24, 400, 40);
}
