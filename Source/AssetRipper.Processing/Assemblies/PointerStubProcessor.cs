using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Import.Structure.Assembly;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Corrects the first value of an <c>out</c> parameter that is a pointer in the empty methods of IL2CPP games.
/// </summary>
/// <remarks>
/// Cpp2IL writes the null of an object into it, which has no form in C# (CS0234, CS0246, CS0269). A pointer needs the number 0.
/// </remarks>
/// <param name="getAssemblies">Gets the names of the assemblies that may be changed, because the exported project gets them.</param>
public sealed class PointerStubProcessor(Func<GameData, IReadOnlySet<string>> getAssemblies) : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		if (manager.ScriptingBackend is not ScriptingBackend.IL2Cpp)
		{
			return;
		}

		bool changed = false;
		manager.GetSkipReport().ForEach(ProjectTypes.Find(manager, getAssemblies(gameData)).All.SelectMany(type => type.Methods), SkipSteps.Script, method =>
		{
			if (method.CilMethodBody is { } body && method.Signature is { } signature && signature.ParameterTypes.Any(IsPointerReference))
			{
				changed |= CorrectStub(method, body.Instructions);
			}
		});
		if (changed)
		{
			manager.ClearStreamCache();
		}
	}

	/// <summary>
	/// Corrects the parameters in the first instructions, before anything else happens.
	/// </summary>
	/// <remarks>
	/// A stub begins with three instructions for each parameter: its address, the value and the store. A recovered body has nothing
	/// like this, because null is no pointer.
	/// </remarks>
	private static bool CorrectStub(MethodDefinition method, CilInstructionCollection instructions)
	{
		bool changed = false;
		for (int i = 0; i + 2 < instructions.Count; i++)
		{
			if (instructions[i].OpCode.FlowControl is not CilFlowControl.Next)
			{
				break;
			}
			if (instructions[i].IsLdarg()
				&& instructions[i + 1].OpCode.Code == CilCode.Ldnull
				&& instructions[i + 2].OpCode.Code == CilCode.Stind_Ref
				&& IsPointerReference(instructions[i].GetParameter(method.Parameters).ParameterType))
			{
				instructions[i + 1].ReplaceWith(CilOpCodes.Ldc_I4_0);
				instructions[i + 2].ReplaceWith(CilOpCodes.Stind_I);
				instructions.Insert(i + 2, CilOpCodes.Conv_U);
				changed = true;
			}
		}
		return changed;
	}

	private static bool IsPointerReference(TypeSignature type)
	{
		return type.StripModifiers() is ByReferenceTypeSignature { BaseType: { } baseType }
			&& baseType.StripModifiers() is PointerTypeSignature or FunctionPointerTypeSignature;
	}
}
