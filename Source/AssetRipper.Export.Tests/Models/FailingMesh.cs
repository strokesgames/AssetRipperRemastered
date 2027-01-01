using AssetRipper.SourceGenerated.Classes.ClassID_43;
using System.Reflection;

namespace AssetRipper.Export.Tests.Models;

/// <summary>
/// A mesh that works until somebody looks at its blend shapes or another property. Create it with <see cref="Create"/>.
/// </summary>
public class FailingMesh : DispatchProxy
{
	private IMesh? mesh;
	private Exception? exception;
	private string[] properties = [];

	/// <param name="mesh">The mesh that has everything else.</param>
	/// <param name="exception">What is thrown instead of the property.</param>
	/// <param name="properties">The names of the properties that throw. When there are none, it is <see cref="IMesh.Shapes"/>.</param>
	public static IMesh Create(IMesh mesh, Exception exception, params string[] properties)
	{
		IMesh result = Create<IMesh, FailingMesh>();
		FailingMesh proxy = (FailingMesh)result;
		proxy.mesh = mesh;
		proxy.exception = exception;
		proxy.properties = properties.Length == 0 ? [nameof(IMesh.Shapes)] : properties;
		return result;
	}

	protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
	{
		if (properties.Any(property => targetMethod!.Name == $"get_{property}"))
		{
			throw exception!;
		}
		return targetMethod!.Invoke(mesh, args);
	}
}
