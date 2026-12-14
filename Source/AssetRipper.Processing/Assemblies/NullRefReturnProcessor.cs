using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Configuration;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Returning a null by reference causes an error before C# 11. This replaces the method body with a throw statement.
/// </summary>
public sealed class NullRefReturnProcessor(ScriptContentLevel scriptContentLevel) : IAssetProcessor
{
	public void Process(GameData gameData) => Process(gameData.AssemblyManager);

	private void Process(IAssemblyManager manager)
	{
		if (manager.ScriptingBackend != ScriptingBackend.IL2Cpp && scriptContentLevel > ScriptContentLevel.Level1)
		{
			return; // Mono doesn't have method stubs, so this isn't necessary.
		}
		// Il2Cpp methods that return by reference are stubs on every level, so they need this.
		// At Level 3, a recovery format may have recovered some of them, so only the stubs are replaced there.
		bool onlyStubs = scriptContentLevel == ScriptContentLevel.Level3;

		manager.ClearStreamCache();

		foreach (MethodDefinition method in manager.GetAllMethods())
		{
			if (method.Signature?.ReturnType is ByReferenceTypeSignature && (!onlyStubs || IsNullReferenceStub(method)))
			{
				method.CilMethodBody = new CilMethodBody();
				CilInstructionCollection instructions = method.CilMethodBody.Instructions;
				instructions.Add(CilOpCodes.Ldnull);
				instructions.Add(CilOpCodes.Throw);
			}
		}
	}

	/// <summary>
	/// The stub returns a null reference: <c>ldc.i4.0; conv.u; ret</c>, after any out parameter initialization.
	/// </summary>
	private static bool IsNullReferenceStub(MethodDefinition method)
	{
		if (method.CilMethodBody is not { } body)
		{
			return true;
		}
		IList<CilInstruction> instructions = body.Instructions;
		int count = instructions.Count;
		return count >= 3
			&& instructions[count - 3] is { } zero && zero.IsLdcI4() && zero.GetLdcI4Constant() == 0
			&& instructions[count - 2].OpCode.Code == CilCode.Conv_U
			&& instructions[count - 1].OpCode.Code == CilCode.Ret
			&& !instructions.Any(i => i.OpCode.FlowControl == CilFlowControl.Call);
	}
}
