using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection;
using System.Reflection.Metadata;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Decides whether an assembly can see the internals of another, as the C# compiler decides it for an assembly that is not strong-named.
/// </summary>
/// <remarks>
/// An exported Unity project is not strong-named, so only <see cref="System.Runtime.CompilerServices.InternalsVisibleToAttribute"/>
/// values without a full public key can name it. The answers are cached per granting assembly.
/// </remarks>
internal sealed class FriendAssemblies
{
	private const string InternalsVisibleToAttribute = "System.Runtime.CompilerServices.InternalsVisibleToAttribute";

	private readonly Dictionary<IModule, HashSet<string>> friends = [];

	/// <summary>
	/// Whether code in one assembly can access the internal members of another.
	/// </summary>
	/// <param name="wanting">The assembly whose code accesses the member.</param>
	/// <param name="granting">The assembly that declares the member.</param>
	public bool HasInternalAccess(IModule wanting, IModule granting)
	{
		if (wanting == granting || string.Equals(wanting.AssemblyName, granting.AssemblyName, StringComparison.OrdinalIgnoreCase))
		{
			return true;
		}
		if (!friends.TryGetValue(granting, out HashSet<string>? names))
		{
			names = new(StringComparer.OrdinalIgnoreCase);
			foreach (IAttribute attribute in granting.GetAssemblyAttributes())
			{
				if (attribute.AttributeType.FullName == InternalsVisibleToAttribute
					&& attribute.FixedArguments.Length == 1
					&& attribute.FixedArguments[0].Value is string friend
					&& TryGetFriendName(friend, out string? name))
				{
					names.Add(name);
				}
			}
			friends.Add(granting, names);
		}
		return names.Contains(wanting.AssemblyName);
	}

	/// <summary>
	/// The assembly name an <see cref="System.Runtime.CompilerServices.InternalsVisibleToAttribute"/> grants access to,
	/// if an assembly that is not strong-named can use it.
	/// </summary>
	/// <remarks>
	/// The compiler ignores a value that is not a valid assembly name. A value with a full public key only matches
	/// an assembly signed with that key, which an exported Unity project does not have. A public key token is not
	/// a public key, so the compiler does not hold it against an unsigned assembly.
	/// </remarks>
	private static bool TryGetFriendName(string value, [NotNullWhen(true)] out string? name)
	{
		if (AssemblyNameInfo.TryParse(value.AsSpan(), out AssemblyNameInfo? info)
			&& info.Name.Length > 0
			&& ((info.Flags & AssemblyNameFlags.PublicKey) == 0 || info.PublicKeyOrToken.IsDefaultOrEmpty))
		{
			name = info.Name;
			return true;
		}
		name = null;
		return false;
	}
}
