using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Makes a nested type as visible as the members that show it.
/// </summary>
/// <remarks>
/// C# does not allow a member whose type is hidden from some of the code that sees the member (CS0050 to CS0061, CS0703). The runtime does
/// not care, and tools that change a finished assembly make use of it.
/// </remarks>
/// <param name="getAssemblies">Gets the names of the assemblies that are exported as source.</param>
public sealed class NestedTypeAccessProcessor(Func<GameData, IReadOnlySet<string>> getAssemblies) : IAssetProcessor
{
	/// <summary>
	/// What a hidden type can become, the most hidden one first.
	/// </summary>
	private static readonly MethodAttributes[] Steps = [MethodAttributes.Assembly, MethodAttributes.Family, MethodAttributes.FamilyOrAssembly, MethodAttributes.Public];

	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		RuntimeContext? context = manager.RuntimeContext;
		ProjectTypes types = ProjectTypes.Find(manager, getAssemblies(gameData));
		List<ShownType> shownTypes = [];
		manager.GetSkipReport().ForEach(types.All, SkipSteps.Script, type =>
		{
			// The decompiler turns the types with such names back into the code that the compiler made them of.
			if (!IsUnspeakable(type))
			{
				shownTypes.AddRange(FindShownTypes(type, context).Where(shown => types.Contains(shown.Type)));
			}
		});

		HashSet<TypeDefinition> widened = new(ReferenceEqualityComparer.Instance);
		bool changed;
		do
		{
			// A type that is seen by more code shows its own members and its base type to that code too.
			changed = false;
			foreach (ShownType shown in shownTypes)
			{
				changed |= TryWiden(shown, context, widened);
			}
		}
		while (changed);

		if (widened.Count > 0)
		{
			manager.ClearStreamCache();
			Logger.Info(LogCategory.Processing, $"{widened.Count} nested types became as visible as the members that show them.");
		}
	}

	private static bool TryWiden(ShownType shown, RuntimeContext? context, HashSet<TypeDefinition> widened)
	{
		AccessDomain domain = shown.GetDomain();
		List<(TypeDefinition Type, MethodAttributes Access)> changes = [];
		TypeDefinition current = shown.Type;
		while (current.DeclaringType is { } parent)
		{
			MethodAttributes access = AccessDomain.GetAccess(current);
			if (!domain.IsWithin(access, parent, context))
			{
				MethodAttributes wider = Steps.First(step => IsWider(step, access) && domain.IsWithin(step, parent, context));
				changes.Add((current, wider));
			}
			current = parent;
		}
		if (changes.Count == 0 || !domain.IsWithin(current.IsPublic ? MethodAttributes.Public : MethodAttributes.Assembly, current, context))
		{
			// Another access of the nested type does not help if the type around it all is hidden.
			return false;
		}
		foreach ((TypeDefinition type, MethodAttributes access) in changes)
		{
			SetAccess(type, access);
			widened.Add(type);
		}
		return true;
	}

	private static bool IsWider(MethodAttributes access, MethodAttributes present)
	{
		return present switch
		{
			MethodAttributes.Public => false,
			MethodAttributes.FamilyOrAssembly => access is MethodAttributes.Public,
			MethodAttributes.Assembly or MethodAttributes.Family => access is MethodAttributes.FamilyOrAssembly or MethodAttributes.Public,
			_ => true,
		};
	}

	private static void SetAccess(TypeDefinition type, MethodAttributes access)
	{
		TypeAttributes visibility = access switch
		{
			MethodAttributes.Assembly => TypeAttributes.NestedAssembly,
			MethodAttributes.Family => TypeAttributes.NestedFamily,
			MethodAttributes.FamilyOrAssembly => TypeAttributes.NestedFamilyOrAssembly,
			_ => TypeAttributes.NestedPublic,
		};
		type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask) | visibility;
	}

	/// <summary>
	/// Finds the nested types that the declaration of a type and of its members show.
	/// </summary>
	private static IEnumerable<ShownType> FindShownTypes(TypeDefinition type, RuntimeContext? context)
	{
		IEnumerable<ITypeDefOrRef?> bases = type.IsInterface ? type.Interfaces.Select(i => i.Interface) : [type.BaseType];
		foreach (TypeDefinition shown in bases.Concat(GetConstraints(type)).SelectMany(b => FindNestedTypes(b, context)))
		{
			yield return new ShownType(shown, type, null);
		}
		foreach (FieldDefinition field in type.Fields)
		{
			if (field.IsPrivate || IsUnspeakable(field.Name))
			{
				continue;
			}
			foreach (TypeDefinition shown in FindNestedTypes(field.Signature?.FieldType, context))
			{
				yield return new ShownType(shown, type, (MethodAttributes)(field.Attributes & FieldAttributes.FieldAccessMask));
			}
		}
		foreach (MethodDefinition method in type.Methods)
		{
			if (method.IsPrivate || IsUnspeakable(method.Name) || method.Signature is not { } signature)
			{
				continue;
			}
			IEnumerable<TypeDefinition> shownTypes = signature.ParameterTypes.Prepend(signature.ReturnType)
				.SelectMany(t => FindNestedTypes(t, context))
				.Concat(GetConstraints(method).SelectMany(t => FindNestedTypes(t, context)));
			foreach (TypeDefinition shown in shownTypes)
			{
				yield return new ShownType(shown, type, method.Attributes & MethodAttributes.MemberAccessMask);
			}
		}
	}

	private static IEnumerable<ITypeDefOrRef?> GetConstraints(IHasGenericParameters owner)
	{
		return owner.GenericParameters.SelectMany(p => p.Constraints).Select(c => c.Constraint);
	}

	private static IEnumerable<TypeDefinition> FindNestedTypes(ITypeDefOrRef? type, RuntimeContext? context)
	{
		if (type is TypeSpecification specification)
		{
			return FindNestedTypes(specification.Signature, context);
		}
		return type?.DeclaringType is not null && type.TryResolve(context, out TypeDefinition? definition) && !IsUnspeakable(definition) ? [definition] : [];
	}

	private static IEnumerable<TypeDefinition> FindNestedTypes(TypeSignature? type, RuntimeContext? context)
	{
		return type switch
		{
			GenericInstanceTypeSignature generic => generic.TypeArguments.SelectMany(t => FindNestedTypes(t, context)).Concat(FindNestedTypes(generic.GenericType, context)),
			TypeSpecificationSignature specification => FindNestedTypes(specification.BaseType, context),
			TypeDefOrRefSignature reference => FindNestedTypes(reference.Type, context),
			_ => [],
		};
	}

	private static bool IsUnspeakable(TypeDefinition type)
	{
		for (TypeDefinition? current = type; current is not null; current = current.DeclaringType)
		{
			if (IsUnspeakable(current.Name))
			{
				return true;
			}
		}
		return false;
	}

	private static bool IsUnspeakable(string? name)
	{
		return name is null || name.Contains('<');
	}

	/// <param name="Type">The nested type.</param>
	/// <param name="Owner">The type that shows it, or whose member shows it.</param>
	/// <param name="Access">The access of the member, or null if the declaration of the owner itself shows the type.</param>
	private readonly record struct ShownType(TypeDefinition Type, TypeDefinition Owner, MethodAttributes? Access)
	{
		/// <summary>
		/// The code that sees the member now. The types around it can have changed.
		/// </summary>
		public AccessDomain GetDomain()
		{
			// The declaration of a type is seen wherever the type is.
			return new AccessDomain(Access ?? MethodAttributes.Public, Owner);
		}
	}
}
