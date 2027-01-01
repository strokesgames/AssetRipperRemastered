using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// The way from a member of the decompiler to the methods in the library of the game.
/// </summary>
internal static class MemberTokens
{
	/// <summary>
	/// The methods of a member: itself, or the accessors of a property or event.
	/// </summary>
	/// <param name="entity">The member. A type and a field have no methods of their own.</param>
	/// <param name="assembly">The name of the assembly that the methods have to be in.</param>
	/// <returns>Their metadata tokens.</returns>
	public static IEnumerable<int> GetMethods(IEntity entity, string assembly)
	{
		IEnumerable<IMethod?> methods = entity switch
		{
			IMethod method => [method],
			IProperty property => [property.Getter, property.Setter],
			IEvent @event => [@event.AddAccessor, @event.RemoveAccessor, @event.InvokeAccessor],
			_ => [],
		};
		return methods.OfType<IMethod>().Select(method => GetToken(method, assembly)).Where(token => token != 0);
	}

	/// <summary>
	/// The metadata token of a member or type.
	/// </summary>
	/// <param name="entity">The member or type.</param>
	/// <param name="assembly">The name of the assembly that it has to be in.</param>
	/// <returns>The token, or 0 if it belongs to another assembly or only exists in the source.</returns>
	public static int GetToken(IEntity entity, string assembly)
	{
		return entity.MetadataToken.IsNil || !string.Equals(entity.ParentModule?.AssemblyName, assembly, StringComparison.Ordinal)
			? 0
			: MetadataTokens.GetToken(entity.MetadataToken);
	}
}
