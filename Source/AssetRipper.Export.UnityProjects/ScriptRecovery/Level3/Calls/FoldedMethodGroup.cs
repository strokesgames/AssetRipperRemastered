using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;

/// <summary>
/// Some of the <see cref="FoldedMethods"/> that take their arguments in the same places.
/// </summary>
internal sealed class FoldedMethodGroup
{
	private readonly bool hasThis;
	private readonly HashSet<ManagedMethod> contents = [];
	private readonly HashSet<MethodDefinition> definitions = [];
	private readonly List<ManagedMethod> methods = [];
	private readonly Dictionary<TypeDefinition, List<ManagedMethod>> methodsByOwner = [];
	private readonly List<ManagedMethod> interfaceMethods = [];

	/// <summary>
	/// Where one of the methods takes its arguments, which is where all of them do.
	/// </summary>
	public MethodPlacement Placement { get; }

	public FoldedMethodGroup(MethodPlacement placement, bool hasThis)
	{
		Placement = placement;
		this.hasThis = hasThis;
	}

	/// <summary>
	/// Adds a method. That is only done before other threads see the group.
	/// </summary>
	public void Add(ManagedMethod method)
	{
		methods.Add(method);
		contents.Add(method);
		definitions.Add(method.Definition);
		TypeDefinition owner = method.Owner.Definition!;
		if (owner.IsInterface)
		{
			interfaceMethods.Add(method);
			return;
		}
		if (!methodsByOwner.TryGetValue(owner, out List<ManagedMethod>? list))
		{
			list = [];
			methodsByOwner.Add(owner, list);
		}
		list.Add(method);
	}

	/// <summary>
	/// Whether a method is one of them.
	/// </summary>
	public bool Contains(ManagedMethod method)
	{
		return contents.Contains(method);
	}

	/// <summary>
	/// Whether a method or an instance of it is one of them.
	/// </summary>
	public bool HasDefinition(MethodDefinition method)
	{
		return definitions.Contains(method);
	}

	/// <summary>
	/// The methods that can be called on an object, as far as its type says so.
	/// </summary>
	/// <param name="model">The types.</param>
	/// <param name="receiver">The static type of the first argument, or null if it is not known.</param>
	public IEnumerable<ManagedMethod> GetMethods(ManagedModel model, ManagedType? receiver)
	{
		if (!hasThis || receiver is null)
		{
			return methods;
		}
		if (receiver is { Kind: ManagedTypeKind.ByReference, ElementType.Definition: { } structure })
		{
			return methodsByOwner.TryGetValue(structure, out List<ManagedMethod>? ofStructure) ? ofStructure : [];
		}
		return receiver is { Kind: ManagedTypeKind.Reference, ElementType: null, Definition.IsInterface: false } ? GetInheritedMethods(model, receiver) : methods;
	}

	private IEnumerable<ManagedMethod> GetInheritedMethods(ManagedModel model, ManagedType receiver)
	{
		for (ManagedType? type = receiver; type is not null; type = model.GetBaseType(type))
		{
			if (methodsByOwner.TryGetValue(type.Definition!, out List<ManagedMethod>? list))
			{
				foreach (ManagedMethod method in list)
				{
					yield return method;
				}
			}
		}
		foreach (ManagedMethod method in interfaceMethods)
		{
			yield return method;
		}
	}
}
