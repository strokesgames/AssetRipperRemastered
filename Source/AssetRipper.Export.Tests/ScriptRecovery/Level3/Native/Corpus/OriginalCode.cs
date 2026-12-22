using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.Tests.ScriptRecovery.Level3.Native.Corpus;

/// <summary>
/// The assemblies that a game was compiled from.
/// </summary>
internal sealed class OriginalCode
{
	private readonly string folder;
	private readonly Dictionary<string, Dictionary<string, MethodDefinition>> assemblies = new(StringComparer.Ordinal);

	public OriginalCode(string folder)
	{
		this.folder = folder;
	}

	/// <summary>
	/// The original body of a method, or null if there is none.
	/// </summary>
	public CilMethodBody? Find(ManagedMethod method)
	{
		string assembly = method.Definition.DeclaringModule?.Assembly?.Name ?? "";
		if (!assemblies.TryGetValue(assembly, out Dictionary<string, MethodDefinition>? methods))
		{
			methods = new(StringComparer.Ordinal);
			string path = Path.Combine(folder, assembly + ".dll");
			if (File.Exists(path))
			{
				foreach (MethodDefinition definition in ModuleDefinition.FromFile(path).GetAllTypes().SelectMany(t => t.Methods))
				{
					methods.TryAdd(GetKey(definition), definition);
				}
			}
			assemblies.Add(assembly, methods);
		}
		return methods.GetValueOrDefault(GetKey(method.Definition))?.CilMethodBody;
	}

	/// <summary>
	/// The first called method, created type or accessed field of a lifted method that its original body does not name, or null.
	/// </summary>
	/// <remarks>
	/// The native compiler inlines, so this does not have to be a mistake.
	/// </remarks>
	public static string? FindForeignMember(LiftedMethod lifted, CilMethodBody body)
	{
		HashSet<string> named = new(StringComparer.Ordinal);
		foreach (object? operand in body.Instructions.Select(i => i.Operand))
		{
			switch (operand)
			{
				case IMethodDescriptor method:
					named.Add($"{method.DeclaringType?.Name}::{method.Name}/{method.Signature?.ParameterTypes.Count}");
					break;
				case IFieldDescriptor field:
					named.Add($"{field.DeclaringType?.Name}::{field.Name}");
					break;
				case string text:
					named.Add(text);
					break;
			}
		}
		HashSet<Term> visited = [];
		foreach (Effect effect in lifted.Blocks[0].Effects)
		{
			if (effect.Method is { } method && !named.Contains($"{method.Definition.DeclaringType!.Name}::{method.Name}/{method.Definition.Signature!.ParameterTypes.Count}"))
			{
				return effect.ToString();
			}
			if (effect.Arguments.Select(a => FindForeignMember(a, named, visited)).FirstOrDefault(m => m is not null) is { } member)
			{
				return member;
			}
		}
		return lifted.Blocks[0].Exit.Value is { } value ? FindForeignMember(value, named, visited) : null;
	}

	/// <summary>
	/// Compares the calls of a lifted method with those of its original body, and the fields that are stored between two calls.
	/// </summary>
	/// <returns>
	/// True if they are the same, false if not, and null if the native compiler has inlined a call, so that they cannot be compared.
	/// </returns>
	public static bool? HasSameOrder(LiftedMethod lifted, CilMethodBody body)
	{
		List<SortedSet<string>> original = [[]];
		foreach (CilInstruction instruction in body.Instructions)
		{
			switch (instruction.OpCode.Code)
			{
				case CilCode.Call or CilCode.Callvirt or CilCode.Newobj:
					IMethodDescriptor method = (IMethodDescriptor)instruction.Operand!;
					original.Add([$"call {method.Name}/{method.Signature?.ParameterTypes.Count}"]);
					original.Add([]);
					break;
				case CilCode.Stfld or CilCode.Stsfld:
					original[^1].Add($"store {((IFieldDescriptor)instruction.Operand!).Name}");
					break;
			}
		}
		List<SortedSet<string>> actual = [[]];
		foreach (Effect effect in lifted.Blocks[0].Effects)
		{
			if (effect.Method is { } method)
			{
				actual.Add([$"call {method.Name}/{method.Definition.Signature!.ParameterTypes.Count}"]);
				actual.Add([]);
			}
			else if (effect.Kind is EffectKind.Store)
			{
				// A structure is stored in parts, and the original names the field that contains it.
				Term address = effect.Arguments[0];
				while (address.Arguments is [{ Kind: TermKind.FieldAddress } outer])
				{
					address = outer;
				}
				actual[^1].Add($"store {((ManagedField)address.Tag!).Name}");
			}
		}
		if (original.Count != actual.Count)
		{
			return null;
		}
		return original.Zip(actual, (a, b) => a.SetEquals(b)).All(s => s);
	}

	private static string? FindForeignMember(Term term, HashSet<string> named, HashSet<Term> visited)
	{
		if (!visited.Add(term))
		{
			return null;
		}
		if (term is { Kind: TermKind.FieldAddress, Tag: ManagedField field } && !named.Contains($"{field.Definition.DeclaringType!.Name}::{field.Name}"))
		{
			return term.ToString();
		}
		if (term is { Kind: TermKind.StringLiteral, Tag: string text } && !named.Contains(text))
		{
			return term.ToString();
		}
		return term.Arguments.Select(a => FindForeignMember(a, named, visited)).FirstOrDefault(m => m is not null);
	}

	private static string GetKey(MethodDefinition method)
	{
		IEnumerable<string> parameters = (method.Signature?.ParameterTypes ?? []).Select(GetName);
		return $"{method.DeclaringType?.FullName}::{method.Name}({string.Join(",", parameters)})";
	}

	private static string GetName(TypeSignature type)
	{
		return type.FullName;
	}
}
