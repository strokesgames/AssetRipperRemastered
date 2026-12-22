using AssetRipper.SourceGenerated.Classes.ClassID_43;
using System.Reflection;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// A mesh that works until somebody looks at its blend shapes. Create it with <see cref="Create"/>.
/// </summary>
public class FailingMesh : DispatchProxy
{
	private IMesh? mesh;
	private Exception? exception;

	/// <param name="mesh">The mesh that has everything else.</param>
	/// <param name="exception">What is thrown instead of the blend shapes.</param>
	public static IMesh Create(IMesh mesh, Exception exception)
	{
		IMesh result = Create<IMesh, FailingMesh>();
		FailingMesh proxy = (FailingMesh)result;
		proxy.mesh = mesh;
		proxy.exception = exception;
		return result;
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		if (targetMethod!.Name == $"get_{nameof(IMesh.Shapes)}")
		{
			throw exception!;
		}
		return targetMethod.Invoke(mesh, args);
	}
}
