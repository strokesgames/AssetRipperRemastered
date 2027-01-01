using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Emulation;

/// <summary>
/// Leads from the names in IL code to the members of the game that they mean.
/// </summary>
/// <remarks>
/// The recovery gives the field of a property the name that a compiler would give it, and a compiler gives its own names to lambda expressions,
/// closures and iterators. Also, C# does not allow every name that a game can have. The order of the members never changes.
/// </remarks>
internal sealed class IlNames
{
	private readonly Dictionary<string, TypeDefinition> recovered = new(StringComparer.Ordinal);
	private readonly Dictionary<string, TypeDefinition> types = new(StringComparer.Ordinal);
	private readonly Dictionary<(string Type, string Name, int Parameters), List<(MethodDefinition Before, MethodDefinition After)>> methods = [];

	/// <param name="modules">The recovered assemblies, whose members have the order of the game.</param>
	/// <param name="pairs">The methods that have other names in the code that is compared, each with the recovered one.</param>
	public IlNames(IEnumerable<ModuleDefinition> modules, IEnumerable<(MethodDefinition Before, MethodDefinition After)> pairs)
	{
		foreach (TypeDefinition type in modules.SelectMany(m => m.GetAllTypes()))
		{
			recovered.TryAdd(type.FullName, type);
		}
		foreach ((MethodDefinition before, MethodDefinition after) in pairs)
		{
			(string, string, int) key = (after.DeclaringType!.FullName, after.Name ?? "", after.Signature!.ParameterTypes.Count);
			if (!methods.TryGetValue(key, out List<(MethodDefinition Before, MethodDefinition After)>? known))
			{
				methods.Add(key, known = []);
			}
			known.Add((before, after));
			if (before.DeclaringType!.FullName != after.DeclaringType.FullName)
			{
				types.TryAdd(after.DeclaringType.FullName, before.DeclaringType);
			}
		}
	}

	/// <summary>
	/// The recovered method that has another name in the code, or null.
	/// </summary>
	public MethodDefinition? FindMethod(IMethodDescriptor method)
	{
		string type = GetName(method.DeclaringType!.ToTypeDefOrRef());
		if (!methods.TryGetValue((type, method.Name ?? "", method.Signature!.ParameterTypes.Count), out List<(MethodDefinition Before, MethodDefinition After)>? known))
		{
			return null;
		}
		if (known.Count == 1)
		{
			return known[0].Before;
		}
		string signature = method.Signature.ToString();
		return known.FirstOrDefault(k => k.After == method || k.After.Signature!.ToString() == signature).Before;
	}

	/// <summary>
	/// The recovered type that has another name in the code, or null.
	/// </summary>
	public TypeDefinition? FindType(string fullName)
	{
		return types.GetValueOrDefault(fullName);
	}

	/// <summary>
	/// The position of a field in its type, or -1 if the recovered type does not have it.
	/// </summary>
	/// <param name="field">The field, as the code names it.</param>
	/// <param name="count">The number of fields of the recovered type.</param>
	public int FindField(IFieldDescriptor field, out int count)
	{
		string fullName = GetName(field.DeclaringType!.ToTypeDefOrRef());
		TypeDefinition? found = FindType(fullName) ?? recovered.GetValueOrDefault(fullName);
		count = found?.Fields.Count ?? 0;
		if (field is FieldDefinition definition && found is not null && found.Fields.IndexOf(definition) is >= 0 and int position)
		{
			// Several fields can have the same name in a game whose names were made unreadable.
			return position;
		}
		for (int i = 0; i < count; i++)
		{
			if (found!.Fields[i].Name == field.Name)
			{
				return i;
			}
		}
		return -1;
	}

	/// <summary>
	/// The full name of a type without the arguments of a generic one.
	/// </summary>
	private static string GetName(ITypeDefOrRef type)
	{
		return type is TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: { } generic } } ? generic.FullName : type.FullName;
	}
}
