using AsmResolver.DotNet;
using AssetRipper.Import.Logging;
using AssetRipper.Import.Structure.Assembly.Managers;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Gives a property or an event and its accessors names that belong together, as in <c>Count</c> and <c>get_Count</c>.
/// </summary>
/// <remarks>
/// <para>
/// An obfuscator gives a method the same name in a whole hierarchy, but every property and event a name of its own. C# has no accessors
/// with other names, and an override or an implementation of a property needs the same name as the original one (CS0115, CS0534, CS0535).
/// So the properties of a hierarchy get the name of their accessors, and if they have the same name already, the accessors get theirs.
/// </para>
/// <para>
/// This comes before <see cref="ObfuscationRepairProcessor"/>, which adds second accessors for the properties that are left.
/// </para>
/// </remarks>
/// <param name="getAssemblies">Gets the names of the assemblies that may be changed, because the exported project gets them.</param>
public sealed class AccessorNameProcessor(Func<GameData, IReadOnlySet<string>> getAssemblies) : IAssetProcessor
{
	public void Process(GameData gameData)
	{
		IAssemblyManager manager = gameData.AssemblyManager;
		ProjectTypes types = ProjectTypes.Find(manager, getAssemblies(gameData));
		List<AccessorOwner> owners = [.. types.All.SelectMany(FindOwners)];
		if (owners.All(owner => owner.HasName(owner.Member.Name)))
		{
			return;
		}

		HashSet<string> accessorNames = [.. owners.SelectMany(owner => owner.Accessors).Select(accessor => accessor.Method.Name!.Value)];
		MethodFamilies families = MethodFamilies.Find(types.All, accessorNames, manager.RuntimeContext);
		List<AccessorGroup> groups = [.. AccessorGroup.FindAll(owners, families, types).Where(group => group.CanBeRenamed && !group.HasUsualNames)];

		KeptNames texts = KeptNames.Find(gameData, [.. groups.SelectMany(group => group.Members).Select(member => member.Name!)]);
		groups.RemoveAll(group => group.GetChangingNames(group.Name).Any(texts.Contains));

		MemberRenames renames = new();
		MemberNameSpace names = new(types, groups.SelectMany(group => group.Members));
		foreach (AccessorGroup group in groups)
		{
			string name = names.FindFreeName(group.Name, group.GetNames);
			if (name != group.Name && (group.HasFixedName || group.GetChangingNames(name).Any(texts.Contains)))
			{
				// The only name that is possible belongs to something else already.
				names.Add(group.Members.Select(member => (member.DeclaringType!, member.Name!)));
				continue;
			}
			group.Rename(name, renames);
			names.Add(group.GetNames(name));
		}
		renames.Apply(manager);
		Logger.Info(LogCategory.Processing, $"{renames.Count} properties, events and accessors got names that belong together.");
	}

	/// <summary>
	/// The properties and events of a type, without those that implement one of an interface explicitly.
	/// </summary>
	/// <remarks>
	/// These have the name of the other property, and only <see cref="ObfuscationRepairProcessor"/> can write it.
	/// </remarks>
	private static IEnumerable<AccessorOwner> FindOwners(TypeDefinition type)
	{
		return AccessorOwner.GetAll(type).Where(owner => !owner.Accessors.Any(accessor => IsExplicit(accessor.Method)));
	}

	/// <summary>
	/// Whether a method names the method that it overrides or implements.
	/// </summary>
	internal static bool IsExplicit(MethodDefinition method)
	{
		return method.Name!.Value.Contains('.') || method.DeclaringType!.MethodImplementations.Any(i => i.Body == method);
	}
}
