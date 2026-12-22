using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Gives a method its generated body.
/// </summary>
/// <remarks>
/// Produced by the emission part. Consumed by whoever runs <see cref="NativeBodyEngine"/>, after a body was accepted. Importing adds
/// references to the module, so calls for methods of one module must not overlap; the caller holds the lock of the module.
/// </remarks>
internal interface IGeneratedBodyImporter
{
	/// <summary>
	/// Imports the operands of a body into the module of the method and replaces the body of the method.
	/// </summary>
	void Attach(MethodDefinition method, GeneratedBody body);
}
