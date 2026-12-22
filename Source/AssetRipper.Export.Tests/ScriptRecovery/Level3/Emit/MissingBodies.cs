using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.Tests.ScriptRecovery.Level3.Fixtures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emit;

/// <summary>
/// Bodies for the methods that a test does not care about, because an assembly cannot be written without them.
/// </summary>
internal static class MissingBodies
{
	/// <summary>
	/// Makes every method of the game that has no body throw.
	/// </summary>
	public static void Add(SampleGame game)
	{
		ModuleDefinition core = game.ObjectConstructor.Definition.DeclaringModule!;
		foreach (MethodDefinition method in game.Scripts.GetAllTypes().Concat(core.GetAllTypes()).SelectMany(t => t.Methods).Where(m => m.CilMethodBody is null))
		{
			CilMethodBody body = new();
			body.Instructions.Add(CilOpCodes.Ldnull);
			body.Instructions.Add(CilOpCodes.Throw);
			method.CilMethodBody = body;
		}
	}
}
