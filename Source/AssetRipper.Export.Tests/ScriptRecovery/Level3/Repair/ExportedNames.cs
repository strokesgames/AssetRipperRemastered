using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Repair;

/// <summary>
/// Gives the members of recovered assemblies the names that they have in the export of the same game.
/// </summary>
/// <remarks>
/// An export renames members of obfuscated games, because C# cannot say everything that metadata can. It changes the assemblies in place
/// and only adds members, so the types, fields and methods still have the same order. The order says which name belongs to which member,
/// and the shape of the members says whether that is true. Bodies stay as they are.
/// </remarks>
internal sealed class ExportedNames
{
	private readonly MemberNames names = new();
	private readonly Dictionary<MethodDefinition, string> oldNames = [];
	private readonly Dictionary<MethodDefinition, MethodDefinition> counterparts = [];
	private readonly HashSet<MethodDefinition> found = [];

	/// <summary>
	/// The number of types, fields and methods with another name.
	/// </summary>
	public int Count => names.Count;

	/// <summary>
	/// The members that have no counterpart in the export.
	/// </summary>
	public List<string> Problems { get; } = [];

	/// <summary>
	/// The methods of the export that the recovered assemblies do not have.
	/// </summary>
	public List<MethodDefinition> Added { get; } = [];

	/// <param name="recovered">The recovered modules. They get other names.</param>
	/// <param name="exported">The modules of the export.</param>
	public ExportedNames(IReadOnlyCollection<ModuleDefinition> recovered, IReadOnlyCollection<ModuleDefinition> exported)
	{
		Dictionary<string, ModuleDefinition> byName = exported.ToDictionary(m => m.Assembly!.Name!.Value, StringComparer.Ordinal);
		foreach (ModuleDefinition module in recovered)
		{
			foreach (MethodDefinition method in module.GetAllTypes().SelectMany(t => t.Methods))
			{
				oldNames.Add(method, method.FullName);
			}
			if (byName.TryGetValue(module.Assembly!.Name!.Value, out ModuleDefinition? counterpart))
			{
				Pair(module.TopLevelTypes, counterpart.TopLevelTypes, module.Assembly.Name);
				Added.AddRange(counterpart.GetAllTypes().SelectMany(t => t.Methods).Where(m => !found.Contains(m)));
			}
			else
			{
				Problems.Add($"{module.Assembly.Name} is not in the export");
			}
		}

		names.Apply(recovered);
	}

	/// <summary>
	/// The full name that a method had before.
	/// </summary>
	public string GetOldName(MethodDefinition method)
	{
		return oldNames[method];
	}

	/// <summary>
	/// The method of the export that a recovered method has become, or null.
	/// </summary>
	public MethodDefinition? FindExported(MethodDefinition method)
	{
		return counterparts.GetValueOrDefault(method);
	}

	private void Pair(IList<TypeDefinition> recovered, IList<TypeDefinition> exported, string place)
	{
		foreach ((TypeDefinition type, TypeDefinition counterpart) in PairInOrder(recovered, exported, HaveSameShape, place))
		{
			if (type.Name != counterpart.Name || type.Namespace != counterpart.Namespace)
			{
				names.Set(type, counterpart.Namespace, counterpart.Name);
			}
			Pair(type.NestedTypes, counterpart.NestedTypes, type.FullName);
			foreach ((FieldDefinition field, FieldDefinition other) in PairInOrder(type.Fields, counterpart.Fields, HaveSameShape, type.FullName))
			{
				if (field.Name != other.Name)
				{
					names.Set(field, other.Name);
				}
			}
			foreach ((MethodDefinition method, MethodDefinition other) in PairInOrder(type.Methods, counterpart.Methods, HaveSameShape, type.FullName))
			{
				counterparts.Add(method, other);
				found.Add(other);
				if (method.Name != other.Name)
				{
					names.Set(method, other.Name);
				}
			}
		}
	}

	/// <summary>
	/// Pairs two lists of which the second one can have more elements at any place.
	/// </summary>
	private List<(T, T)> PairInOrder<T>(IList<T> recovered, IList<T> exported, Func<T, T, bool> match, string place) where T : IFullNameProvider
	{
		List<(T, T)> result = [];
		int next = 0;
		foreach (T member in recovered)
		{
			int index = next;
			while (index < exported.Count && !match.Invoke(member, exported[index]))
			{
				index++;
			}
			if (index == exported.Count)
			{
				Problems.Add($"{place}: no counterpart of {member.FullName}");
				continue;
			}
			result.Add((member, exported[index]));
			next = index + 1;
		}
		return result;
	}

	private static bool HaveSameShape(TypeDefinition a, TypeDefinition b)
	{
		return a.GenericParameters.Count == b.GenericParameters.Count
			&& a.IsInterface == b.IsInterface
			&& a.IsValueType == b.IsValueType
			&& a.NestedTypes.Count <= b.NestedTypes.Count
			&& IsPartOf(a.Fields, b.Fields, HaveSameShape)
			&& IsPartOf(a.Methods, b.Methods, HaveSameShape);
	}

	/// <summary>
	/// Whether a list becomes another one if more elements are added.
	/// </summary>
	private static bool IsPartOf<T>(IList<T> recovered, IList<T> exported, Func<T, T, bool> match)
	{
		int found = 0;
		for (int i = 0; i < exported.Count && found < recovered.Count; i++)
		{
			found += match.Invoke(recovered[found], exported[i]) ? 1 : 0;
		}
		return found == recovered.Count;
	}

	private static bool HaveSameShape(FieldDefinition a, FieldDefinition b)
	{
		return a.IsStatic == b.IsStatic && a.Signature!.FieldType.ElementType == b.Signature!.FieldType.ElementType;
	}

	private static bool HaveSameShape(MethodDefinition a, MethodDefinition b)
	{
		return a.IsStatic == b.IsStatic
			&& a.IsConstructor == b.IsConstructor
			&& a.GenericParameters.Count == b.GenericParameters.Count
			&& a.Signature!.ParameterTypes.Select(GetKind).SequenceEqual(b.Signature!.ParameterTypes.Select(GetKind))
			&& GetKind(a.Signature.ReturnType) == GetKind(b.Signature.ReturnType);
	}

	/// <summary>
	/// The kind of a type without the modifiers, which the metadata of IL2CPP does not have.
	/// </summary>
	private static ElementType GetKind(TypeSignature type)
	{
		return type is CustomModifierTypeSignature modifier ? GetKind(modifier.BaseType) : type.ElementType;
	}
}
