using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Globalization;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Logic;

/// <summary>
/// The members, texts and numbers that a body uses. That is what is left to look at if nobody can prove what two bodies do.
/// </summary>
/// <remarks>
/// Two bodies that use the same things can still do something else, so this never says that they are the same. It only finds those that
/// certainly are not. What a compiler decides itself does not count: helper methods, the objects for lambda expressions and iterators, and
/// whether a property or its field is used.
/// </remarks>
internal sealed class MemberUse
{
	/// <summary>
	/// The methods that a compiler can use for something that the source says in another way.
	/// </summary>
	private static readonly HashSet<string> Helpers = new(StringComparer.Ordinal)
	{
		"System.String::Concat", "System.String::Format", "System.String::op_Equality", "System.String::op_Inequality",
		"System.Object::.ctor", "System.Object::ToString", "System.Object::Equals", "System.Object::GetHashCode", "System.Array::Empty", "System.Activator::CreateInstance", "System.Type::GetTypeFromHandle",
		"System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray", "System.Runtime.CompilerServices.RuntimeHelpers::get_OffsetToStringData",
		"System.Environment::get_CurrentManagedThreadId", "System.Threading.Thread::get_CurrentThread", "System.Threading.Thread::get_ManagedThreadId",
		"System.IDisposable::Dispose", "System.Threading.Monitor::Enter", "System.Threading.Monitor::Exit", "System.Threading.Interlocked::CompareExchange",
		"System.Delegate::Combine", "System.Delegate::Remove",
	};

	private readonly MatchedMembers members;
	private readonly ManagedModel model;
	private readonly ManagedModel scripts;
	private readonly HashSet<MethodDefinition> visited = [];
	private readonly HashSet<string> things = new(StringComparer.Ordinal);
	private readonly HashSet<string> numbers = new(StringComparer.Ordinal);
	private readonly HashSet<string> fractions = new(StringComparer.Ordinal);
	private readonly HashSet<string> texts = new(StringComparer.Ordinal);
	private bool hasTable;

	/// <param name="members">Finds the members of both.</param>
	/// <param name="model">The assemblies with the body.</param>
	/// <param name="scripts">The compiled scripts, whose members count.</param>
	private MemberUse(MatchedMembers members, ManagedModel model, ManagedModel scripts)
	{
		this.members = members;
		this.model = model;
		this.scripts = scripts;
	}

	/// <summary>
	/// Names something that only one of two bodies uses, or returns null.
	/// </summary>
	/// <param name="members">Finds the members of both.</param>
	/// <param name="game">The assemblies of the game.</param>
	/// <param name="before">The method of the game.</param>
	/// <param name="scripts">The compiled scripts.</param>
	/// <param name="after">The method of the compiled scripts.</param>
	public static string? FindDifference(MatchedMembers members, ManagedModel game, MethodDefinition before, ManagedModel scripts, MethodDefinition after)
	{
		ManagedMethod context = scripts.GetManagedMethod(after);
		MemberUse a = new(members, game, scripts);
		a.Read(before, context);
		MemberUse b = new(members, scripts, scripts);
		b.Read(after, context);
		if (a.texts.Where(t => !b.texts.Any(o => o.Contains(t, StringComparison.Ordinal))).Order(StringComparer.Ordinal).FirstOrDefault() is { } text)
		{
			return $"does not use the text \"{text}\" any more";
		}
		if (b.texts.Where(t => !a.texts.Any(t.Contains) && !a.texts.Any(o => o.Contains(t, StringComparison.Ordinal))).Order(StringComparer.Ordinal).FirstOrDefault() is { } newText)
		{
			return $"uses the text \"{newText}\", which it did not before";
		}
		if (a.things.Except(b.things).Order(StringComparer.Ordinal).FirstOrDefault() is { } lost)
		{
			return $"does not use {lost} any more";
		}
		if (b.things.Except(a.things).Order(StringComparer.Ordinal).FirstOrDefault() is { } added)
		{
			return $"uses {added}, which it did not before";
		}
		if (a.fractions.Except(b.fractions).Order(StringComparer.Ordinal).FirstOrDefault() is { } lostFraction)
		{
			return $"does not use {lostFraction} any more";
		}
		if (b.fractions.Except(a.fractions).Order(StringComparer.Ordinal).FirstOrDefault() is { } newFraction)
		{
			return $"uses {newFraction}, which it did not before";
		}
		// A table of jumps, the search for a text and the states of an iterator have numbers of their own.
		if (a.hasTable || b.hasTable || SourceNames.IsStateMachine(before.DeclaringType!))
		{
			return null;
		}
		// If both sides have a number of their own, one can be computed from the others, such as a limit that is one higher.
		string[] lostNumbers = [.. a.numbers.Where(n => !HasNearly(b.numbers, n)).Order(StringComparer.Ordinal)];
		string[] newNumbers = [.. b.numbers.Where(n => !HasNearly(a.numbers, n)).Order(StringComparer.Ordinal)];
		return (lostNumbers, newNumbers) switch
		{
			([string number, ..], []) => $"does not use {number} any more",
			([], [string number, ..]) => $"uses {number}, which it did not before",
			_ => null,
		};
	}

	/// <summary>
	/// Whether a number or one of its neighbors is there. A compiler can write <c>x &gt;= 100</c> as <c>x &gt; 99</c>.
	/// </summary>
	private static bool HasNearly(HashSet<string> numbers, string number)
	{
		if (numbers.Contains(number) || !long.TryParse(number, CultureInfo.InvariantCulture, out long value))
		{
			return numbers.Contains(number);
		}
		// The bits of a small negative number can also be a large one.
		value = value is > int.MaxValue and <= uint.MaxValue ? value - uint.MaxValue - 1 : value;
		return IsThere((Int128)value + 1) || IsThere((Int128)value - 1);

		bool IsThere(Int128 neighbor)
		{
			return FoldedNumbers.IsSmall(neighbor) || numbers.Contains(neighbor.ToString(CultureInfo.InvariantCulture));
		}
	}

	private void Read(MethodDefinition method, ManagedMethod context)
	{
		if (!visited.Add(method) || method.CilMethodBody is not { } body)
		{
			return;
		}
		foreach ((string number, bool isWhole) in FoldedNumbers.Read(body))
		{
			(isWhole ? numbers : fractions).Add(number);
		}
		foreach (CilInstruction instruction in body.Instructions)
		{
			switch (instruction.Operand)
			{
				case string text:
					AddText(text);
					break;
				case IMethodDescriptor callee when instruction.OpCode.OperandType is CilOperandType.InlineMethod:
					AddMethod(callee, context);
					break;
				case IFieldDescriptor field when instruction.OpCode.OperandType is CilOperandType.InlineField:
					AddField(field, context);
					break;
				case ITypeDefOrRef type when instruction.OpCode.Code is CilCode.Isinst:
					AddType(type, context);
					break;
			}
			hasTable |= instruction.OpCode.Code is CilCode.Switch;
		}
	}

	private void AddText(string text)
	{
		foreach ((string? literal, _, _) in FormatString.Parse(text) ?? [(text, 0, "")])
		{
			if (!string.IsNullOrEmpty(literal))
			{
				texts.Add(literal);
			}
		}
	}

	private void AddType(ITypeDefOrRef type, ManagedMethod context)
	{
		if (Find(() => members.GetType(type, context)) is { } found)
		{
			// A compiler knows which interfaces an array or a class has, and does not ask.
			if (found.Definition is not { IsInterface: true })
			{
				things.Add($"the type {found}");
			}
		}
		else if (type.Name?.Value.StartsWith('<') is not true)
		{
			things.Add($"the type {type.FullName}");
		}
	}

	private void AddField(IFieldDescriptor field, ManagedMethod context)
	{
		string name = field.Name!;
		if (field.DeclaringType is null or { Namespace: "System", Name: nameof(Decimal) } || IsGenerated(field.DeclaringType) || (field.DeclaringType is { Namespace: "System" } tuple && tuple.Name?.StartsWith("ValueTuple`") is true) || (name.StartsWith('<') && GetPropertyName(name) is null))
		{
			return;
		}
		if (Find(() => members.GetField(field, context)) is not { } found)
		{
			things.Add(field.FullName);
		}
		else if (!DelegateCaches.IsCache(found.Definition) && !IsGenerated(found.Owner.Definition))
		{
			things.Add($"{found.Owner}::{GetPropertyName(name) ?? found.Name}");
		}
	}

	private void AddMethod(IMethodDescriptor method, ManagedMethod context)
	{
		ManagedMethod? found = Find(() => members.GetMethod(method, context));
		if (method.TryResolve(model.Context, out MethodDefinition? definition) && (IsGenerated(definition) || (found is null ? definition.Semantics is null && GeneratedNames.IsMarked(definition) : IsGenerated(found.Definition))))
		{
			if (definition.Name == "ComputeStringHash")
			{
				// The search for a text in a switch.
				hasTable = true;
				return;
			}
			// The code of a lambda expression or an iterator is a part of the source of this method.
			Read(definition, context);
			foreach (MethodDefinition runner in definition.IsConstructor ? definition.DeclaringType!.Methods.Where(m => m.Name == "MoveNext") : [])
			{
				Read(runner, context);
			}
			return;
		}
		if (found is null)
		{
			things.Add(method.FullName);
			return;
		}
		if (Helpers.Contains($"{found.Owner}::{found.Name}") || IsTuple(found.Owner) || found is { Name: nameof(ToString), Definition.Parameters.Count: 0 } || found.Owner.IsNullable
			|| found.Owner.Definition is { Namespace.Value: "System", Name.Value: nameof(IntPtr) or nameof(UIntPtr) or nameof(Decimal) })
		{
			return;
		}
		if (FindPropertyOfField(found.Definition) is { } property)
		{
			things.Add($"{found.Owner}::{property}");
			return;
		}
		things.Add(FindDeclaration(found).ToString());
	}

	/// <summary>
	/// Whether a type is a tuple, which a compiler only creates if it has to.
	/// </summary>
	private static bool IsTuple(ManagedType type)
	{
		return type.Definition is { Namespace.Value: "System" } definition && definition.Name!.Value.StartsWith("ValueTuple`", StringComparison.Ordinal);
	}

	/// <summary>
	/// The method that a virtual one replaces. A compiler can name either of them.
	/// </summary>
	private ManagedMethod FindDeclaration(ManagedMethod method)
	{
		ManagedMethod result = method;
		for (ManagedType? type = scripts.GetBaseType(method.Owner); type is not null && result.Definition is { IsVirtual: true, IsNewSlot: false }; type = scripts.GetBaseType(type))
		{
			foreach (MethodDefinition candidate in type.Definition?.Methods ?? [])
			{
				if (candidate.IsVirtual && candidate.Name == method.Name && candidate.Parameters.Count == method.Definition.Parameters.Count && candidate.GenericParameters.Count == method.GenericArguments.Length)
				{
					ManagedMethod other = scripts.GetManagedMethod(type, candidate, method.GenericArguments);
					if (other.ArgumentTypes.RemoveAt(0).SequenceEqual(method.ArgumentTypes.RemoveAt(0)))
					{
						result = other;
						break;
					}
				}
			}
		}
		return result;
	}

	/// <summary>
	/// The name of a property whose method does nothing but use its field, or null.
	/// </summary>
	private static string? FindPropertyOfField(MethodDefinition method)
	{
		string name = method.Name!;
		if (!name.StartsWith("get_", StringComparison.Ordinal) && !name.StartsWith("set_", StringComparison.Ordinal))
		{
			return null;
		}
		string property = name[4..];
		return method.DeclaringType!.Fields.Any(f => GetPropertyName(f.Name!) == property) ? property : null;
	}

	private static string? GetPropertyName(string field)
	{
		const string End = ">k__BackingField";
		return field.StartsWith('<') && field.EndsWith(End, StringComparison.Ordinal) ? field[1..^End.Length] : null;
	}

	/// <summary>
	/// Whether a compiler made a method or the type around it. An obfuscator can have taken the name away in the game, but not in the scripts.
	/// </summary>
	private static bool IsGenerated(MethodDefinition method)
	{
		return IsGenerated(method.DeclaringType) || method.Name!.Value.StartsWith('<');
	}

	private static bool IsGenerated(ITypeDescriptor? type)
	{
		// If the decompiler cannot undo such a type, it shows it, and writes the first character as a number.
		return type?.Name is { } name && (name.StartsWith('<') || name.StartsWith("_003C", StringComparison.Ordinal) || IsGenerated(type.DeclaringType));
	}

	private static T? Find<T>(Func<T> find) where T : class
	{
		try
		{
			return find.Invoke();
		}
		catch (StubException)
		{
			return null;
		}
	}
}
