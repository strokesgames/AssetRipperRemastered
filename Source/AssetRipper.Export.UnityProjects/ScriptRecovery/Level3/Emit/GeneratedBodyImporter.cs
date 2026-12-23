using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Moves a body into the module of its method.
/// </summary>
internal sealed class GeneratedBodyImporter : IGeneratedBodyImporter
{
	/// <inheritdoc/>
	/// <remarks>
	/// The method keeps its old body if an operand cannot be imported. Importing adds references to the module, which other threads may
	/// do at the same time, so it takes the lock of the module that all of them use.
	/// </remarks>
	public void Attach(MethodDefinition method, GeneratedBody body)
	{
		ModuleDefinition module = method.DeclaringModule!;
		lock (module)
		{
			ReferenceImporter importer = module.DefaultImporter;
			foreach (CilLocalVariable local in body.Body.LocalVariables)
			{
				local.VariableType = importer.ImportTypeSignature(local.VariableType);
			}
			foreach (CilInstruction instruction in body.Body.Instructions)
			{
				instruction.Operand = MemberReferences.Import(importer, instruction.Operand);
			}
			foreach (CilExceptionHandler handler in body.Body.ExceptionHandlers)
			{
				handler.ExceptionType = (ITypeDefOrRef?)MemberReferences.Import(importer, handler.ExceptionType);
			}
		}
		method.CilMethodBody = body.Body;
		body.Body.Instructions.CalculateOffsets();
		body.Body.MaxStack = (ushort)body.Body.ComputeMaxStack();
	}
}
