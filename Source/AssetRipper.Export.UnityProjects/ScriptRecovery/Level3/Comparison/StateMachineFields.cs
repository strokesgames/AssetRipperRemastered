using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Proof;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Comparison;

/// <summary>
/// The fields of the object in which an iterator or an async method keeps where it is and what its variables hold.
/// </summary>
internal sealed class StateMachineFields
{
	private const string StateName = "<>1__state";
	private const string ValueName = "<>2__current";
	private readonly HashSet<ManagedField> exposed = [];

	/// <summary>
	/// The type of the object.
	/// </summary>
	public ManagedType Owner { get; }

	/// <summary>
	/// The field with the number of the state.
	/// </summary>
	public ManagedField State { get; }

	/// <summary>
	/// The number of the state in which the method starts.
	/// </summary>
	public int FirstState { get; }

	/// <summary>
	/// The fields whose values matter only to the method itself.
	/// </summary>
	public IReadOnlyList<ManagedField> Variables { get; }

	private StateMachineFields(ManagedModel model, ManagedType owner, FieldDefinition state)
	{
		Owner = owner;
		State = model.GetManagedField(owner, state);
		// An iterator has a current value, and starts with 0. An async method starts with -1.
		FirstState = owner.Definition!.Fields.Any(f => f.Name == ValueName) ? 0 : -1;
		Variables = [.. owner.Definition.Fields.Where(IsVariable).Select(f => model.GetManagedField(owner, f))];
	}

	/// <summary>
	/// The fields that a method of such an object works with, or null if the method belongs to something else.
	/// </summary>
	/// <param name="model">The types.</param>
	/// <param name="method">The method.</param>
	/// <param name="members">Finds the members that the bodies name.</param>
	/// <param name="bodies">The bodies of the method.</param>
	public static StateMachineFields? Find(ManagedModel model, ManagedMethod method, IIlMembers members, params ReadOnlySpan<CilMethodBody> bodies)
	{
		if (!method.HasThis || method.Owner.Definition is not { } type || !SourceNames.IsStateMachine(type) || type.Fields.FirstOrDefault(f => f.Name == StateName) is not { } state)
		{
			return null;
		}
		StateMachineFields result = new(model, method.Owner, state);
		foreach (CilMethodBody body in bodies)
		{
			for (int i = 0; i + 1 < body.Instructions.Count; i++)
			{
				if (body.Instructions[i] is { OpCode.Code: CilCode.Ldflda, Operand: IFieldDescriptor operand } && body.Instructions[i + 1].OpCode.Code is not (CilCode.Ldfld or CilCode.Initobj))
				{
					// Somebody else can get the address of the field and change it later.
					result.exposed.Add(members.GetField(operand, method));
				}
			}
		}
		return result;
	}

	/// <summary>
	/// Whether nobody but the method can change what is at an address.
	/// </summary>
	public bool IsPrivate(Term address)
	{
		return FindField(address) is { } field && !exposed.Contains(field);
	}

	/// <summary>
	/// Whether nobody but the method can see what is at an address.
	/// </summary>
	public bool IsVariable(Term address)
	{
		return FindField(address) is { } field && IsVariable(field.Definition);
	}

	/// <summary>
	/// The field of the object in which an address lies, or null.
	/// </summary>
	private ManagedField? FindField(Term address)
	{
		while (address is { Kind: TermKind.FieldAddress, Arguments: [Term container], Tag: ManagedField field })
		{
			if (container is { Kind: TermKind.Argument } && container.Value == UInt128.Zero && field.Owner == Owner)
			{
				return field;
			}
			address = container;
		}
		return null;
	}

	/// <summary>
	/// The caller gets the current value, and the builder of an async method runs what comes next. The names of the others say what they had
	/// at the start, except for the state and the variables of the source.
	/// </summary>
	private static bool IsVariable(FieldDefinition field)
	{
		string name = field.Name!;
		return !field.IsStatic && name is not (ValueName or "<>t__builder" or "<>4__this")
			&& !name.StartsWith("<>3__", StringComparison.Ordinal) && !name.StartsWith("<>l__", StringComparison.Ordinal);
	}
}
