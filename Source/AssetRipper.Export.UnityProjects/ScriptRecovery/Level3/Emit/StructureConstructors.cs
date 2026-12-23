using AsmResolver.DotNet;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Calls;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Layout;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;
using System.Collections.Concurrent;
using System.Collections.Immutable;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Emit;

/// <summary>
/// Finds the constructors that make structures out of their parts.
/// </summary>
/// <remarks>
/// Native compilers put these constructors into their callers, so the machine code has nothing but the parts. Which constructor it was
/// makes no difference if several give the same structure. The one with the most parameters is taken, because it says the most.
/// </remarks>
internal sealed class StructureConstructors
{
	private readonly ManagedModel model;
	private readonly IAccessRules access;
	private readonly ICalleeSummaries summaries;
	private readonly InliningOrder order;
	private readonly ConcurrentDictionary<ManagedType, ImmutableArray<ConstructorRecipe>> recipes = new();

	/// <summary>
	/// The operators that make structures.
	/// </summary>
	public StructureOperators Operators { get; }

	public StructureConstructors(ManagedModel model, IAccessRules access, ICalleeSummaries summaries)
	{
		this.model = model;
		this.access = access;
		this.summaries = summaries;
		order = new InliningOrder(access, summaries);
		Operators = new StructureOperators(model, access, summaries);
	}

	/// <summary>
	/// The constructor calls that the source of a method could have for a structure, the best one first.
	/// </summary>
	/// <param name="caller">The method.</param>
	/// <param name="terms">Its factory.</param>
	/// <param name="types">The parts of structures.</param>
	/// <param name="structure">The structure.</param>
	/// <param name="type">Its type.</param>
	public IEnumerable<(ManagedMethod Constructor, ImmutableArray<Term> Arguments)> Find(ManagedMethod caller, TermFactory terms, ITypeLayout types, Term structure, ManagedType type)
	{
		foreach (ConstructorRecipe recipe in recipes.GetOrAdd(type, FindRecipes))
		{
			ManagedMethod constructor = recipe.Constructor;
			if (order.IsAllowed(caller, recipe.Callee)
				&& access.CanAccess(caller, constructor, type)
				&& !access.IsCompilerGenerated(caller, constructor)
				&& recipe.FindArguments(terms, structure, types) is { } arguments)
			{
				yield return (constructor, arguments);
			}
		}
	}

	private ImmutableArray<ConstructorRecipe> FindRecipes(ManagedType type)
	{
		List<ConstructorRecipe> result = [];
		foreach (MethodDefinition definition in type.Definition?.Methods ?? [])
		{
			if (!definition.IsConstructor || definition.IsStatic || definition.Signature!.ParameterTypes.Count == 0)
			{
				continue;
			}
			try
			{
				if (ConstructorRecipe.Create(summaries, model.GetManagedMethod(type, definition, [])) is { } recipe)
				{
					result.Add(recipe);
				}
			}
			catch (StubException)
			{
				// The signature has something that the model does not know, which is no problem of the caller.
			}
		}
		return [.. result.OrderByDescending(r => r.Arguments.Length)];
	}
}
