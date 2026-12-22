using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Native;

/// <summary>
/// Lifts x86-64 methods. It keeps nothing between two methods, so any number of threads can use it.
/// </summary>
internal sealed class MethodLifter : IMethodLifter
{
	private readonly LifterServices services;

	public MethodLifter(LifterServices services)
	{
		this.services = services;
	}

	public LiftedMethod Lift(ManagedMethod method, MethodCode code, TermFactory terms)
	{
		ValueRules.CheckSupported(method.ReturnType);
		LiftedBlock block = new NativeEvaluator(services, terms, method, code).Run();
		return new LiftedMethod(method, terms, [], [block]);
	}
}
