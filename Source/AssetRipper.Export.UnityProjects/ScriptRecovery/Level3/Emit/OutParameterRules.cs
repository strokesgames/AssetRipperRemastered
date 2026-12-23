using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Collections.Immutable;
using System.Globalization;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Makes sure that a body gives every <c>out</c> parameter a value before it reads it, calls a method of it, passes it on or returns.
/// </summary>
/// <remarks>
/// <para>
/// IL has no such rule, but C# refuses everything else. For a structure, all of its fields need a value. An assignment to a field gives it
/// one, but the setter of a property is a method of the structure, so everything needs a value before it: <c>other = default;</c> comes
/// before <c>other.Name = name;</c>.
/// </para>
/// <para>
/// This looks at the finished IL and not at the plan, because only there it is clear which store has become a call. What the body does is
/// proven somewhere else.
/// </para>
/// </remarks>
internal sealed class OutParameterRules
{
	private readonly ManagedMethod method;
	private readonly CilMethodBody body;
	private readonly IlCode code;
	private readonly ImmutableHashSet<string> places;
	private readonly Dictionary<int, (ImmutableHashSet<string> Missing, ImmutableArray<string?> Stack)> known = [];
	private readonly Queue<int> open = [];

	private OutParameterRules(ManagedMethod method, CilMethodBody body, ImmutableHashSet<string> places)
	{
		this.method = method;
		this.body = body;
		this.places = places;
		code = new IlCode(body, true);
	}

	/// <summary>
	/// Describes the first use that C# refuses, or returns null.
	/// </summary>
	/// <param name="method">The method.</param>
	/// <param name="types">The leaves of structures, or null if the method has none.</param>
	/// <param name="body">The new body.</param>
	public static string? FindProblem(ManagedMethod method, ITypeLayout? types, CilMethodBody body)
	{
		ImmutableHashSet<string>.Builder places = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
		for (int i = method.HasThis ? 1 : 0; i < method.ArgumentTypes.Length; i++)
		{
			if (method.ArgumentTypes[i] is { Kind: ManagedTypeKind.ByReference, ElementType: { } type } && ParameterRules.IsAssignedFirst(method, i))
			{
				places.UnionWith(GetLeaves(types, type).Select(p => p.Aggregate(GetPlace(i), (place, field) => GetPlace(place, field.Definition))));
			}
		}
		return places.Count == 0 ? null : new OutParameterRules(method, body, places.ToImmutable()).Run();
	}

	/// <summary>
	/// The fields that need a value on their own. A structure without fields always has one.
	/// </summary>
	private static IEnumerable<ImmutableArray<ManagedField>> GetLeaves(ITypeLayout? types, ManagedType type)
	{
		return type.Kind is ManagedTypeKind.Struct && types?.GetLeaves(type) is { } leaves ? leaves.Select(l => l.Path) : [[]];
	}

	private static string GetPlace(int argument)
	{
		return argument.ToString(CultureInfo.InvariantCulture);
	}

	/// <summary>
	/// The name of a field inside of a place. Two fields of an obfuscated structure can have the same name, but not the same number.
	/// </summary>
	private static string GetPlace(string container, FieldDefinition? field)
	{
		return $"{container}/{field?.DeclaringType?.Fields.IndexOf(field) ?? -1}";
	}

	private string? Run()
	{
		Reach(0, places, []);
		while (open.TryDequeue(out int index))
		{
			(ImmutableHashSet<string> missing, ImmutableArray<string?> values) = known[index];
			foreach (IlPart part in code.Regions.GetPlace(index).Where(p => p.IsBlock))
			{
				foreach (IlClause clause in code.Regions.All[part.Region].Clauses)
				{
					// An exception can come before the instruction has done anything.
					Reach(clause.Start, missing, clause.Kind is IlClauseKind.Catch ? [null] : []);
				}
			}
			Stack<string?> stack = new(values);
			if (Follow(code.Instructions[index], ref missing, stack) is { } place)
			{
				return $"instruction {index} uses out parameter {place} before it has a value";
			}
			// A finally block runs after an exception, too. What the way out of the try block has done does not depend on it.
			bool isLeave = code.Instructions[index].OpCode.Code is CilCode.Leave or CilCode.Leave_S;
			bool isEnd = code.Instructions[index].OpCode.Code is CilCode.Endfinally;
			foreach (int next in isLeave ? code.GetTargets(index) : isEnd ? [] : code.GetSuccessors(index).Where(n => n < code.Instructions.Length))
			{
				Reach(next, missing, isLeave ? [] : [.. stack.Reverse()]);
			}
		}
		return null;
	}

	/// <summary>
	/// Notes that a way leads to an instruction. A place is missing there if it is on any of the ways.
	/// </summary>
	private void Reach(int index, ImmutableHashSet<string> missing, ImmutableArray<string?> stack)
	{
		if (known.TryGetValue(index, out (ImmutableHashSet<string> Missing, ImmutableArray<string?> Stack) before))
		{
			ImmutableHashSet<string> joined = before.Missing.Union(missing);
			if (joined.Count == before.Missing.Count)
			{
				return;
			}
			missing = joined;
			stack = before.Stack;
		}
		known[index] = (missing, stack);
		open.Enqueue(index);
	}

	/// <summary>
	/// Follows an instruction.
	/// </summary>
	/// <param name="instruction">The instruction.</param>
	/// <param name="missing">The places that have no value yet.</param>
	/// <param name="stack">The places whose addresses are on the evaluation stack, and null for everything else.</param>
	/// <returns>The place that it uses too early, or null.</returns>
	private string? Follow(CilInstruction instruction, ref ImmutableHashSet<string> missing, Stack<string?> stack)
	{
		if (instruction.IsLdarg())
		{
			string place = GetPlace(instruction.GetParameter(method.Definition.Parameters).MethodSignatureIndex);
			stack.Push(places.Any(p => IsIn(p, place)) ? place : null);
			return null;
		}
		bool isReturn = instruction.OpCode.Code is CilCode.Ret;
		// The end of a block takes everything from the stack.
		int count = isReturn || instruction.OpCode.Code is CilCode.Leave or CilCode.Leave_S or CilCode.Endfinally ? stack.Count : instruction.GetStackPopCount(body);
		// The last operand comes first.
		string?[] operands = [.. Enumerable.Range(0, count).Select(_ => stack.TryPop(out string? operand) ? operand : null)];
		if (isReturn)
		{
			return missing.Order(StringComparer.Ordinal).FirstOrDefault();
		}
		switch (instruction.OpCode.Code)
		{
			case CilCode.Dup:
				stack.Push(operands[0]);
				stack.Push(operands[0]);
				return null;
			case CilCode.Pop:
				return null;
			case CilCode.Ldflda:
				stack.Push(operands[0] is { } container ? GetPlace(container, Resolve(instruction)) : null);
				return null;
			case CilCode.Ldfld:
				stack.Push(null);
				return FindMissing(missing, operands[0] is { } structure ? GetPlace(structure, Resolve(instruction)) : null);
			case CilCode.Initobj:
				missing = Assign(missing, operands[0]);
				return null;
			case CilCode.Stfld:
				missing = Assign(missing, operands[1] is { } target ? GetPlace(target, Resolve(instruction)) : null);
				return FindMissing(missing, operands[0]);
			case CilCode.Stobj or CilCode.Stind_Ref or CilCode.Stind_I or CilCode.Stind_I1 or CilCode.Stind_I2 or CilCode.Stind_I4 or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8:
				missing = Assign(missing, operands[1]);
				return FindMissing(missing, operands[0]);
		}
		for (int i = 0; i < instruction.GetStackPushCount(); i++)
		{
			stack.Push(null);
		}
		IMethodDescriptor? callee = instruction.Operand as IMethodDescriptor;
		int parameters = callee?.Signature?.ParameterTypes.Count ?? 0;
		ImmutableHashSet<string> before = missing;
		for (int i = 0; i < operands.Length; i++)
		{
			if (i < parameters && operands[i] is not null && IsOut(callee!, parameters - i))
			{
				missing = Assign(missing, operands[i]);
			}
			else if (FindMissing(before, operands[i]) is { } used)
			{
				return used;
			}
		}
		return null;
	}

	private static ImmutableHashSet<string> Assign(ImmutableHashSet<string> missing, string? place)
	{
		return place is null ? missing : missing.Except(missing.Where(p => IsIn(p, place)));
	}

	private static string? FindMissing(ImmutableHashSet<string> missing, string? place)
	{
		return place is null ? null : missing.Where(p => IsIn(p, place) || IsIn(place, p)).Order(StringComparer.Ordinal).FirstOrDefault();
	}

	/// <summary>
	/// Whether a place is another one or a part of it.
	/// </summary>
	private static bool IsIn(string part, string whole)
	{
		return part.StartsWith(whole, StringComparison.Ordinal) && (part.Length == whole.Length || part[whole.Length] == '/');
	}

	private FieldDefinition? Resolve(CilInstruction instruction)
	{
		return ((IFieldDescriptor)instruction.Operand!).TryResolve(Context, out FieldDefinition? field) ? field : null;
	}

	private bool IsOut(IMethodDescriptor callee, int position)
	{
		return callee.TryResolve(Context, out MethodDefinition? definition) && definition.ParameterDefinitions.FirstOrDefault(p => p.Sequence == position) is { IsOut: true, IsIn: false };
	}

	private RuntimeContext? Context => method.Definition.DeclaringModule?.RuntimeContext;
}
