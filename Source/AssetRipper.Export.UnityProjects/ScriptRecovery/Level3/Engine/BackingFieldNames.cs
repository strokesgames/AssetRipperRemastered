using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;

/// <summary>
/// Names the fields of auto-properties after their properties again.
/// </summary>
/// <remarks>
/// <para>
/// Only the name says which property such a field belongs to. An obfuscator gives both a new name, and most of them do not know that they
/// belong together. Then every method that uses the property seems to use a field that source code cannot name.
/// </para>
/// <para>
/// The code of the accessors shows the pairs: the getter returns nothing but the field, and the setter stores nothing but its argument
/// there. The names of fields that Unity serializes are in the assets of the game, so they stay as they are.
/// </para>
/// </remarks>
internal sealed class BackingFieldNames
{
	private const string Prefix = "<";
	private const string Suffix = ">k__BackingField";
	private readonly ManagedModel model;
	private readonly ICalleeSummaries summaries;

	/// <param name="model">The types.</param>
	/// <param name="summaries">What the accessors do.</param>
	public BackingFieldNames(ManagedModel model, ICalleeSummaries summaries)
	{
		this.model = model;
		this.summaries = summaries;
	}

	/// <summary>
	/// Renames the fields of some types.
	/// </summary>
	/// <returns>The number of fields that have the name of their property now.</returns>
	public int Restore(IEnumerable<TypeDefinition> types)
	{
		return types.Sum(Restore);
	}

	private int Restore(TypeDefinition type)
	{
		List<FieldDefinition> fields = [.. type.Fields.Where(f => HasGeneratedName(f) && AutoProperties.Find(f) is null && !IsSerialized(f))];
		if (fields.Count == 0)
		{
			return 0;
		}
		List<(FieldDefinition Field, PropertyDefinition Property)> pairs = [];
		foreach (PropertyDefinition property in type.Properties.Where(p => !type.Fields.Any(f => f.Name == GetFieldName(p))))
		{
			pairs.AddRange(fields.Where(f => BelongTogether(f, property)).Select(f => (f, property)));
		}
		int count = 0;
		foreach (IGrouping<FieldDefinition, PropertyDefinition> group in pairs.GroupBy(p => p.Field, p => p.Property))
		{
			// A property that only returns another one has the same code. The compiler marks the accessors that it has written itself.
			PropertyDefinition[] candidates = group.Count() == 1 ? [.. group] : [.. group.Where(HasGeneratedAccessor)];
			if (candidates is [PropertyDefinition property])
			{
				group.Key.Name = GetFieldName(property);
				count++;
			}
		}
		return count;
	}

	private static string GetFieldName(PropertyDefinition property)
	{
		return $"{Prefix}{property.Name}{Suffix}";
	}

	private static bool HasGeneratedName(FieldDefinition field)
	{
		return field.Name?.Value is { } name && name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(Suffix, StringComparison.Ordinal);
	}

	private static bool IsSerialized(FieldDefinition field)
	{
		return field.CustomAttributes.Any(a => a.Constructor?.DeclaringType is { Namespace.Value: "UnityEngine", Name.Value: "SerializeField" or "SerializeReference" });
	}

	private static bool HasGeneratedAccessor(PropertyDefinition property)
	{
		return (property.GetMethod ?? property.SetMethod)?.CustomAttributes.Any(a => a.Constructor?.DeclaringType is { Name.Value: "CompilerGeneratedAttribute" }) is true;
	}

	/// <summary>
	/// Whether all accessors of a property do nothing but read or write a field.
	/// </summary>
	private bool BelongTogether(FieldDefinition field, PropertyDefinition property)
	{
		if (property.GetMethod is null && property.SetMethod is null)
		{
			return false;
		}
		try
		{
			return (property.GetMethod is not { } getter || IsAccessor(getter, field, Returns))
				&& (property.SetMethod is not { } setter || IsAccessor(setter, field, Stores));
		}
		catch (StubException)
		{
			// The signature has something that the model does not know.
			return false;
		}
	}

	private bool IsAccessor(MethodDefinition method, FieldDefinition definition, Func<Accessor, ManagedField, ImmutableArray<LayoutLeaf>, bool> fits)
	{
		if (method.IsStatic != definition.IsStatic || method.IsAbstract || summaries.FindMeaning(model.GetManagedMethod(method)) is not { } meaning
			|| meaning.Method.Blocks is not [{ Exit.Kind: BlockExitKind.Return }])
		{
			return false;
		}
		ManagedField field = model.GetManagedField(meaning.Method.Method.Owner, definition);
		ImmutableArray<LayoutLeaf>? leaves = field.Type.Kind is ManagedTypeKind.Struct ? meaning.Method.Types?.GetLeaves(field.Type) : [new LayoutLeaf([], 0, field.Type)];
		return leaves is { IsEmpty: false } known && fits(new Accessor(meaning), field, known);
	}

	private static bool Returns(Accessor getter, ManagedField field, ImmutableArray<LayoutLeaf> leaves)
	{
		if (!getter.Block.Effects.IsEmpty || getter.Method.ReturnType != field.Type)
		{
			return false;
		}
		ImmutableArray<Term> values = [.. leaves.Select(l => getter.Recorder.Load(getter.GetAddress(field, l), l.Type))];
		return getter.Find(getter.Block.Exit.Value) == (field.Type.Kind is ManagedTypeKind.Struct ? getter.Terms.Aggregate(field.Type, values) : values[0]);
	}

	private static bool Stores(Accessor setter, ManagedField field, ImmutableArray<LayoutLeaf> leaves)
	{
		if (setter.Method.ArgumentTypes[^1] != field.Type || setter.Block.Effects.Length != leaves.Length)
		{
			return false;
		}
		for (int i = 0; i < leaves.Length; i++)
		{
			Term value = setter.Arguments[^1];
			setter.Recorder.Store(0, setter.GetAddress(field, leaves[i]), leaves[i].Type, field.Type.Kind is ManagedTypeKind.Struct ? setter.Terms.Member(value, i, leaves[i].Type) : value);
		}
		return setter.Recorder.Effects.Count == leaves.Length && setter.Recorder.Effects.All(setter.Contains);
	}

	/// <summary>
	/// The machine code of an accessor, next to what the code of a compiler would do.
	/// </summary>
	/// <remarks>
	/// The terms of a finished method belong to all threads and get no new ones, so everything is compared in a factory of its own.
	/// </remarks>
	private sealed class Accessor
	{
		private readonly TermTransfer transfer;

		/// <summary>
		/// The accessor.
		/// </summary>
		public ManagedMethod Method { get; }

		/// <summary>
		/// Its only block.
		/// </summary>
		public LiftedBlock Block { get; }

		/// <summary>
		/// The factory for what the compiler would write.
		/// </summary>
		public TermFactory Terms { get; }

		/// <summary>
		/// Records what the compiler would write.
		/// </summary>
		public EffectRecorder Recorder { get; }

		/// <summary>
		/// The arguments of the accessor.
		/// </summary>
		public ImmutableArray<Term> Arguments { get; }

		public Accessor(CalleeMeaning meaning)
		{
			Method = meaning.Method.Method;
			Block = meaning.Method.Blocks[0];
			Terms = new TermFactory(EngineLimits.Default);
			Recorder = new EffectRecorder(Terms, 0, [], []);
			Arguments = [.. Method.ArgumentTypes.Select((t, i) => Terms.Argument(i, t))];
			transfer = new TermTransfer(Terms);
			for (int i = 0; i < Arguments.Length; i++)
			{
				transfer.Set(meaning.Arguments[i], Arguments[i]);
			}
			if (meaning.Memories[0][0] is { } memory)
			{
				transfer.Set(memory, Recorder.Memory);
			}
		}

		/// <summary>
		/// A value of the machine code, or null if there is none or if it depends on anything else.
		/// </summary>
		public Term? Find(Term? value)
		{
			return value is null ? null : transfer.TryGet(value);
		}

		/// <summary>
		/// Whether the machine code stores the same value in the same place.
		/// </summary>
		public bool Contains(Effect store)
		{
			return Block.Effects.Any(e => e.Kind == store.Kind && e.Type == store.Type && e.Arguments.Select(Find).SequenceEqual(store.Arguments));
		}

		/// <summary>
		/// The address of a part of a field.
		/// </summary>
		public Term GetAddress(ManagedField field, LayoutLeaf leaf)
		{
			return leaf.Path.Aggregate(Terms.FieldAddress(field.IsStatic ? null : Arguments[0], field), Terms.FieldAddress);
		}
	}
}
