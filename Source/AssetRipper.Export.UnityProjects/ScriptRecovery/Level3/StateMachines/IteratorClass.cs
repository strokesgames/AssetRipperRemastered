using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using System.Globalization;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.StateMachines;

/// <summary>
/// The class that a C# compiler makes for an iterator, and its members.
/// </summary>
internal sealed class IteratorClass
{
	private const string StateField = "<>1__state";
	private const string CurrentField = "<>2__current";
	private const string ThisField = "<>4__this";

	/// <summary>
	/// The start of the names of the fields that keep the arguments for the next enumerator.
	/// </summary>
	private const string KeptPrefix = "<>3__";

	/// <summary>
	/// The start of the names of the methods for the <c>finally</c> blocks.
	/// </summary>
	private const string FinallyPrefix = "<>m__Finally";

	private const string DisposeMethod = "System.IDisposable.Dispose";

	/// <summary>
	/// The state inside of the first <c>try</c> block with a <c>finally</c> block. The next ones have smaller numbers.
	/// </summary>
	public const int FirstInnerState = -3;

	/// <summary>
	/// The class.
	/// </summary>
	public TypeDefinition Type { get; }

	/// <summary>
	/// The method whose source has the code of the iterator. It creates an object of the class.
	/// </summary>
	public MethodDefinition Start { get; }

	/// <summary>
	/// The method that runs to the next <c>yield return</c>.
	/// </summary>
	public MethodDefinition MoveNext { get; }

	/// <summary>
	/// The constructor, which gets the first state.
	/// </summary>
	public MethodDefinition Constructor { get; }

	private IteratorClass(TypeDefinition type, MethodDefinition start, MethodDefinition moveNext, MethodDefinition constructor)
	{
		Type = type;
		Start = start;
		MoveNext = moveNext;
		Constructor = constructor;
	}

	/// <summary>
	/// Finds the members of the class of an iterator.
	/// </summary>
	/// <param name="start">The method whose source could be an iterator.</param>
	/// <returns>Null if the method creates no such object, or only in a way that the decompiler does not know.</returns>
	public static IteratorClass? Find(MethodDefinition start)
	{
		if (start.CilMethodBody?.Instructions.FirstOrDefault(i => i.OpCode.Code is CilCode.Newobj) is not { Operand: IMethodDescriptor { DeclaringType: { } created } }
			|| !SourceNames.IsStateMachine(created)
			|| GetDefinition(created) is not { } type
			|| !SourceNames.IsIteratorOf(start, type))
		{
			return null;
		}
		MethodDefinition? moveNext = type.Methods.FirstOrDefault(m => m.Name == "MoveNext");
		MethodDefinition? constructor = type.Methods.FirstOrDefault(m => m.IsConstructor && !m.IsStatic);
		return moveNext?.CilMethodBody is null || constructor?.CilMethodBody is null ? null : new IteratorClass(type, start, moveNext, constructor);
	}

	/// <summary>
	/// The name of the field of the class that an instruction uses, or null if it uses another one.
	/// </summary>
	public string? GetField(CilInstruction instruction)
	{
		return instruction.Operand is IFieldDescriptor { DeclaringType: { } owner, Name.Value: { } name } && GetDefinition(owner) == Type ? name : null;
	}

	/// <summary>
	/// The method that ends the iterator early.
	/// </summary>
	public MethodDefinition? Dispose => Type.Methods.FirstOrDefault(m => m.Name == DisposeMethod);

	/// <summary>
	/// Whether a call reaches the method that ends the iterator early.
	/// </summary>
	public bool IsDispose(IMethodDescriptor callee)
	{
		return callee.Name == DisposeMethod && callee.DeclaringType is { } owner && GetDefinition(owner) == Type;
	}

	/// <summary>
	/// The state inside of the <c>try</c> block whose <c>finally</c> block a call runs, or null if it calls something else.
	/// </summary>
	public int? GetFinallyState(IMethodDescriptor callee)
	{
		return callee.Name is { } name && callee.DeclaringType is { } owner && GetDefinition(owner) == Type ? GetFinallyState(name) : null;
	}

	/// <summary>
	/// The states inside of the <c>try</c> blocks with a <c>finally</c> block.
	/// </summary>
	public IEnumerable<int> InnerStates => Type.Methods.Select(m => GetFinallyState(m.Name!)).OfType<int>();

	/// <summary>
	/// The method with the <c>finally</c> block of a <c>try</c> block.
	/// </summary>
	/// <param name="state">The state inside of the <c>try</c> block.</param>
	public MethodDefinition? FindFinally(int state)
	{
		return Type.Methods.FirstOrDefault(m => GetFinallyState(m.Name!) == state);
	}

	private static int? GetFinallyState(string name)
	{
		return name.StartsWith(FinallyPrefix, StringComparison.Ordinal) && int.TryParse(name.AsSpan(FinallyPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
			? FirstInnerState + 1 - number
			: null;
	}

	/// <summary>
	/// Whether a field has the state.
	/// </summary>
	public static bool IsState(string? field)
	{
		return field == StateField;
	}

	/// <summary>
	/// Whether a field has the last value of the iterator.
	/// </summary>
	public static bool IsCurrent(string? field)
	{
		return field == CurrentField;
	}

	/// <summary>
	/// Whether a field has the object that the iterator was called on.
	/// </summary>
	public static bool IsThis(string? field)
	{
		return field == ThisField;
	}

	/// <summary>
	/// Describes a field that would not have its value in the source, or returns null.
	/// </summary>
	/// <remarks>
	/// The decompiler makes a parameter of each field that gets an argument, and a variable of every other field. If nobody can see how the
	/// field of a parameter gets its value, that would be a variable without one.
	/// </remarks>
	/// <param name="used">The fields that the code of the iterator uses.</param>
	public string? FindUnknownField(IEnumerable<string> used)
	{
		HashSet<string> known = FindArguments();
		return used.FirstOrDefault(f => f.StartsWith(KeptPrefix, StringComparison.Ordinal) || (!known.Contains(f) && (IsThis(f) || !f.StartsWith('<'))));
	}

	/// <summary>
	/// The fields that are variables in the source, and not arguments or something that the source does not have. The rules for closures see
	/// to the objects of lambda expressions.
	/// </summary>
	/// <param name="used">The fields that the code of the iterator uses.</param>
	public IEnumerable<string> FindVariables(IEnumerable<string> used)
	{
		HashSet<string> known = FindArguments();
		return used.Where(f => !known.Contains(f) && !IsState(f) && !IsCurrent(f) && !IsThis(f) && !ClosureRules.IsHoisted(f));
	}

	/// <summary>
	/// The fields that have their values before the iterator starts.
	/// </summary>
	private HashSet<string> FindArguments()
	{
		HashSet<string> known = [.. GetStores(Start).Select(s => s.Field)];
		if (Type.Methods.FirstOrDefault(m => m.Name?.Value.EndsWith(".GetEnumerator", StringComparison.Ordinal) is true && m.Name != "System.Collections.IEnumerable.GetEnumerator") is { } getEnumerator)
		{
			// The object of an enumerable keeps the arguments and gives them to each enumerator.
			known.UnionWith(GetStores(getEnumerator).Where(s => s.Source is not null && known.Contains(s.Source)).Select(s => s.Field).ToArray());
		}
		return known;
	}

	/// <summary>
	/// The fields of the class that a method stores to, and for each the field that the value comes from, if it does.
	/// </summary>
	private IEnumerable<(string Field, string? Source)> GetStores(MethodDefinition method)
	{
		CilInstructionCollection code = method.CilMethodBody!.Instructions;
		for (int i = 1; i < code.Count; i++)
		{
			if (code[i].OpCode.Code is CilCode.Stfld && GetField(code[i]) is { } field)
			{
				yield return (field, code[i - 1].OpCode.Code is CilCode.Ldfld ? GetField(code[i - 1]) : null);
			}
		}
	}

	/// <summary>
	/// The definition of a type of the game, also for a generic instance.
	/// </summary>
	public static TypeDefinition? GetDefinition(ITypeDescriptor type)
	{
		return (type is TypeSpecification { Signature: { } signature } ? signature.GetUnderlyingTypeDefOrRef() : type) as TypeDefinition;
	}
}
