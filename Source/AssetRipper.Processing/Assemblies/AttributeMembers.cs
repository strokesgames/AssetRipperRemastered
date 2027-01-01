using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AssetRipper.Import.Skipping;

namespace AssetRipper.Processing.Assemblies;

/// <summary>
/// Reads the arguments of an attribute, and finds the members that it sets in its brackets, as in <c>[Command(Name = "door")]</c>.
/// </summary>
internal static class AttributeMembers
{
	/// <summary>
	/// The arguments of an attribute, or null if they cannot be read, for example because of an enum from a library that is not there.
	/// </summary>
	public static CustomAttributeSignature? TryRead(CustomAttribute attribute)
	{
		try
		{
			// All arguments are read together, the first time that somebody asks for one.
			return attribute.Signature is { FixedArguments: not null } signature ? signature : null;
		}
		catch (Exception exception) when (SkippableFailure.IsSkippable(exception))
		{
			return null;
		}
	}

	/// <summary>
	/// Finds the property or the field of an argument, in the type of the attribute or in one of its base types.
	/// </summary>
	/// <returns>The member, or null if there is none with this name.</returns>
	public static IMemberDefinition? Find(CustomAttribute attribute, CustomAttributeNamedArgument argument, RuntimeContext? context)
	{
		ITypeDefOrRef? type = attribute.Constructor?.DeclaringType;
		while (type is not null && type.TryResolve(context, out TypeDefinition? definition))
		{
			IMemberDefinition? member = argument.MemberType is CustomAttributeArgumentMemberType.Property
				? definition.Properties.FirstOrDefault(p => p.Name == argument.MemberName)
				: definition.Fields.FirstOrDefault(f => f.Name == argument.MemberName);
			if (member is not null)
			{
				return member;
			}
			type = definition.BaseType;
		}
		return null;
	}
}
