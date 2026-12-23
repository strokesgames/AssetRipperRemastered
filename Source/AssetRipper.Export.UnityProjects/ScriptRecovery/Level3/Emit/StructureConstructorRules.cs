using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Makes sure that a constructor of a structure gives every field a value before it uses the structure or returns.
/// </summary>
/// <remarks>
/// The versions of C# that Unity supports refuse everything else. Machine code that does not do it comes from code that is not C#, or
/// something was misunderstood.
/// </remarks>
internal sealed class StructureConstructorRules
{
	private readonly ManagedModel model;
	private readonly LiftedMethod method;
	private readonly Term self;
	private readonly HashSet<Term> locations = [];

	private StructureConstructorRules(ManagedModel model, LiftedMethod method)
	{
		this.model = model;
		this.method = method;
		self = method.Terms.Argument(0, method.Method.ArgumentTypes[0]);
		AddLocations(self, method.Method.Owner);
	}

	/// <summary>
	/// Checks a method, which may be anything.
	/// </summary>
	/// <exception cref="StubException">C# has no such constructor.</exception>
	public static void Check(ManagedModel model, LiftedMethod method)
	{
		if (method.Method is { IsInstanceConstructor: true, Owner.Kind: not ManagedTypeKind.Reference })
		{
			new StructureConstructorRules(model, method).Check();
		}
	}

	private void Check()
	{
		HashSet<Term>?[] missing = new HashSet<Term>?[method.Blocks.Length];
		missing[0] = locations;
		Stack<int> pending = new([0]);
		while (pending.TryPop(out int index))
		{
			LiftedBlock block = method.Blocks[index];
			HashSet<Term> rest = FindMissing(block, missing[index]!);
			foreach (BlockEdge edge in block.Exit.Edges)
			{
				// A field is missing if it is on any way into the block.
				int count = missing[edge.Target]?.Count ?? -1;
				HashSet<Term> target = missing[edge.Target] ??= [];
				target.UnionWith(rest);
				if (target.Count != count)
				{
					pending.Push(edge.Target);
				}
			}
		}
	}

	/// <summary>
	/// The locations that still have no value at the end of a block.
	/// </summary>
	private HashSet<Term> FindMissing(LiftedBlock block, HashSet<Term> missingOnEntry)
	{
		HashSet<Term> missing = [.. missingOnEntry];
		foreach (Effect effect in block.Effects)
		{
			if (effect.Kind is EffectKind.Store)
			{
				CheckUse(effect.Arguments[1], missing);
				missing.Remove(effect.Arguments[0]);
			}
			else if (effect is { Kind: EffectKind.Call, Method.IsInstanceConstructor: true } && effect.Arguments[0] == self)
			{
				missing.Clear();
			}
			else
			{
				foreach (Term argument in effect.Arguments)
				{
					CheckUse(argument, missing);
				}
			}
		}
		if (block.Exit.Value is { } value)
		{
			CheckUse(value, missing);
		}
		foreach (Term argument in block.Exit.Edges.SelectMany(e => e.Arguments))
		{
			CheckUse(argument, missing);
		}
		return block.Exit.Kind is BlockExitKind.Return && missing.Count > 0 ? throw CreateException(missing) : missing;
	}

	/// <summary>
	/// Checks that nothing uses the structure while a field has no value. Reading a single field that has one would be fine, but the
	/// value is known then and nothing has to be read.
	/// </summary>
	private void CheckUse(Term value, HashSet<Term> missing)
	{
		if (missing.Count > 0 && Uses(value, []))
		{
			throw CreateException(missing);
		}
	}

	private bool Uses(Term term, HashSet<Term> visited)
	{
		return visited.Add(term) && (term == self || TermLeaves.GetOperands(term).ToArray().Any(a => Uses(a, visited)));
	}

	private void AddLocations(Term container, ManagedType type)
	{
		foreach (FieldDefinition definition in type.Definition!.Fields.Where(f => !f.IsStatic))
		{
			ManagedField field = model.GetManagedField(type, definition);
			Term address = method.Terms.FieldAddress(container, field);
			if (field.Type.Kind is ManagedTypeKind.Struct)
			{
				AddLocations(address, field.Type);
			}
			else
			{
				locations.Add(address);
			}
		}
	}

	private static StubException CreateException(HashSet<Term> missing)
	{
		Term first = missing.MinBy(t => t.Id)!;
		return new StubException(StubReason.ConstructorChain, $"{first.Tag} has no value yet");
	}
}
