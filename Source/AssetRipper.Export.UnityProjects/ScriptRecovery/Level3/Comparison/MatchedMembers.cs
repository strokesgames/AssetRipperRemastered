using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// Gives the members that the IL of two builds names as members of one of them.
/// </summary>
internal sealed class MatchedMembers : IIlMembers
{
	private readonly ManagedModel recovered;
	private readonly ManagedModel original;
	private readonly MemberMap map;
	private readonly HashSet<ModuleDefinition> recoveredModules;
	private readonly Dictionary<ManagedField, ManagedField> own = [];
	private readonly Dictionary<(ManagedType Owner, FieldDefinition Definition), ManagedField> extra = [];

	/// <summary>
	/// The fields that hold different values in the two builds, although they have the same meaning. The recovered body gets its own version
	/// of each, see <see cref="GetOwnField"/>.
	/// </summary>
	public IReadOnlySet<ManagedField> Separated { get; set; } = ImmutableHashSet<ManagedField>.Empty;

	/// <param name="recovered">The build with the recovered bodies.</param>
	/// <param name="original">The build with the original bodies, whose members are used.</param>
	/// <param name="map">Finds the members of the first build in the second one.</param>
	public MatchedMembers(ManagedModel recovered, ManagedModel original, MemberMap map)
	{
		this.recovered = recovered;
		this.original = original;
		this.map = map;
		recoveredModules = recovered == original ? [] : [.. recovered.Context.GetLoadedAssemblies().SelectMany(a => a.Modules)];
	}

	public ManagedType GetType(ITypeDefOrRef type, ManagedMethod context)
	{
		return IsRecovered(type)
			? Close(Require(map.Find(recovered.GetManagedType(type)), type.FullName), context)
			: original.GetManagedType(type, context);
	}

	public ManagedType GetType(TypeSignature type, ManagedMethod context)
	{
		return original.GetManagedType(type, context);
	}

	/// <summary>
	/// The type of a local variable of a recovered body.
	/// </summary>
	public ManagedType GetRecoveredType(TypeSignature type, ManagedMethod context)
	{
		return Close(Require(map.Find(recovered.GetManagedType(type)), type.FullName), context);
	}

	/// <summary>
	/// The instance of a generic method for all reference types, or the method itself if it is not generic. That is what is compared.
	/// </summary>
	public ManagedMethod GetInstance(ManagedMethod method)
	{
		MethodDefinition definition = method.Definition;
		return method.IsGeneric
			? original.GetManagedMethod(original.GetInstance(definition.DeclaringType!, [.. definition.DeclaringType!.GenericParameters.Select(original.GetSharedReference)]), definition,
				[.. definition.GenericParameters.Select(original.GetSharedReference)])
			: method;
	}

	public ManagedField GetField(IFieldDescriptor field, ManagedMethod context)
	{
		if (!IsRecovered(field))
		{
			return original.GetManagedField(field, context);
		}
		ManagedField found = recovered.GetManagedField(field);
		if (map.Find(found) is not { } counterpart || (DelegateCaches.IsCache(found.Definition) && !DelegateCaches.IsCache(counterpart.Definition)))
		{
			return FindOwnField(found, context) ?? throw new StubException(StubReason.UnresolvedMetadata, $"{field.FullName} is not in the original build");
		}
		ManagedField result = Close(counterpart, context);
		return Separated.Contains(result) ? GetOwnField(result) : result;
	}

	/// <summary>
	/// A field that stands for another one in the recovered body only.
	/// </summary>
	public ManagedField GetOwnField(ManagedField field)
	{
		if (!own.TryGetValue(field, out ManagedField? result))
		{
			FieldDefinition definition = new(field.Definition.Name, field.Definition.Attributes, field.Definition.Signature);
			own.Add(field, result = new ManagedField(field.Owner, definition, field.Type));
		}
		return result;
	}

	/// <summary>
	/// Whether a field is one that the other build does not have, see <see cref="FindOwnField"/>.
	/// </summary>
	public static bool IsOnlyInRecovered(ManagedField field)
	{
		return field.Definition.DeclaringType is { } type && type != field.Owner.Definition;
	}

	/// <summary>
	/// A field for something that only the compiler of the recovered build keeps in a field: a variable of an iterator or a lambda expression,
	/// an argument that the iterator never uses, or a delegate. Null if the field is something else.
	/// </summary>
	private ManagedField? FindOwnField(ManagedField field, ManagedMethod context)
	{
		bool isMade = DelegateCaches.IsCache(field.Definition) || (map.Find(field.Owner)?.Definition is { } made && !field.IsStatic && (SourceNames.IsStateMachine(made) || SourceNames.IsClosure(made)));
		if (!isMade || map.Find(field.Owner) is not { } owner || map.Find(field.Type) is not { } type)
		{
			return null;
		}
		owner = Close(owner, context);
		if (!extra.TryGetValue((owner, field.Definition), out ManagedField? result))
		{
			extra.Add((owner, field.Definition), result = new ManagedField(owner, field.Definition, Close(type, context)));
		}
		return result;
	}

	public ManagedMethod GetMethod(IMethodDescriptor method, ManagedMethod context)
	{
		return IsRecovered(method)
			? Close(Require(map.Find(Resolve(recovered, method, null)), method.FullName), context)
			: Resolve(original, method, context);
	}

	/// <summary>
	/// The method that a reference names. If there is none, the reference can have another modifier in its signature, such as the one for
	/// <c>in</c>, which IL2CPP does not keep.
	/// </summary>
	private static ManagedMethod Resolve(ManagedModel model, IMethodDescriptor method, ManagedMethod? context)
	{
		try
		{
			return model.GetManagedMethod(method, context);
		}
		catch (StubException) when (method.DeclaringType is ITypeDefOrRef && method.Signature is not null)
		{
			ManagedType owner = model.GetManagedType((ITypeDefOrRef)method.DeclaringType, context);
			string[] parameters = [.. method.Signature.ParameterTypes.Select(GetPlainName)];
			MethodDefinition[] found = [.. (owner.Definition?.Methods ?? []).Where(m => m.Name == method.Name && m.IsStatic != method.Signature.HasThis
				&& m.GenericParameters.Count == method.Signature.GenericParameterCount && m.Signature!.ParameterTypes.Select(GetPlainName).SequenceEqual(parameters))];
			if (found is not [MethodDefinition only])
			{
				throw;
			}
			ImmutableArray<ManagedType> arguments = method is MethodSpecification { Signature: { } signature } ? [.. signature.TypeArguments.Select(t => model.GetManagedType(t, context))] : [];
			return model.GetManagedMethod(owner, only, arguments);
		}
	}

	private static string GetPlainName(TypeSignature type)
	{
		return type switch
		{
			CustomModifierTypeSignature modifier => GetPlainName(modifier.BaseType),
			ByReferenceTypeSignature reference => $"{GetPlainName(reference.BaseType)}&",
			_ => type.FullName,
		};
	}

	/// <summary>
	/// Replaces the generic parameters of the method in which a member is named.
	/// </summary>
	private ManagedType Close(ManagedType type, ManagedMethod context)
	{
		return type.HasGenericParameters ? original.GetManagedType(type.Signature, context) : type;
	}

	private ManagedField Close(ManagedField field, ManagedMethod context)
	{
		return field.Owner.HasGenericParameters ? original.GetManagedField(Close(field.Owner, context), field.Definition) : field;
	}

	private ManagedMethod Close(ManagedMethod method, ManagedMethod context)
	{
		return method.Owner.HasGenericParameters || method.GenericArguments.Any(a => a.HasGenericParameters)
			? original.GetManagedMethod(Close(method.Owner, context), method.Definition, [.. method.GenericArguments.Select(a => Close(a, context))])
			: method;
	}

	private bool IsRecovered(IMemberDescriptor member)
	{
		return (member as IModuleProvider)?.ContextModule is { } module && recoveredModules.Contains(module);
	}

	private static T Require<T>(T? member, string name) where T : class
	{
		return member ?? throw new StubException(StubReason.UnresolvedMetadata, $"{name} is not in the original build");
	}
}
