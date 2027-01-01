using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Loop;

/// <summary>
/// Finds out whether the code of the game uses a member. Such a member must not disappear.
/// </summary>
/// <remarks>
/// In doubt the answer is yes: a member that stays without its code does less harm than one that is missing. All assemblies are read once,
/// when the first question comes.
/// </remarks>
/// <param name="libraries">The assemblies of the game.</param>
internal sealed class MemberUsage(GameLibraries libraries)
{
	private readonly Lazy<IReadOnlyList<Library>> read = new(() => Read(libraries));

	/// <summary>
	/// Whether other code of the game uses a member.
	/// </summary>
	public bool IsUsed(IEntity entity)
	{
		if (entity is not IMember { DeclaringTypeDefinition: { } type } member || type.Kind is TypeKind.Enum || member is IField { IsConst: true })
		{
			// The compiled code has the values of constants and no trace of their names.
			return true;
		}
		if (IsCalledThroughBase(member, type) || type.GetAllBaseTypes().Any(b => b.IsKnownType(KnownTypeCode.Attribute)))
		{
			return true;
		}

		string assembly = type.ParentModule?.AssemblyName ?? "";
		HashSet<string> names = [.. GetCompiledMembers(member).Select(m => m.Name)];
		HashSet<int> tokens = [.. GetCompiledMembers(member).Select(m => MemberTokens.GetToken(m, assembly)).Where(token => token != 0)];
		if (libraries.Find(assembly) is not { } own || tokens.Count == 0)
		{
			return true;
		}

		IReadOnlySet<int> self = GeneratedMethods.AddTo(own, tokens);
		foreach (Library library in read.Value)
		{
			bool isOwn = library.Name == assembly;
			if (member is not IField && library.Texts.Contains(member.Name))
			{
				// Invoke("Open"), SendMessage("Open") and reflection.
				return true;
			}
			if (isOwn && tokens.Any(token => library.HasOtherUser(token, self))
				|| library.FindReferences(names, type).Any(token => !isOwn || library.HasOtherUser(token, self)))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary>
	/// An override or a member of an interface is called without its own name, or its absence changes which code runs.
	/// </summary>
	private static bool IsCalledThroughBase(IMember member, ITypeDefinition type)
	{
		return member.IsOverride
			|| member.IsExplicitInterfaceImplementation
			|| member is not IField && type.GetAllBaseTypes().Any(b => b.Kind is TypeKind.Interface or TypeKind.Unknown && (b.Kind is TypeKind.Unknown || b.GetMembers(m => m.Name == member.Name).Any()));
	}

	private static IEnumerable<IMember> GetCompiledMembers(IMember member)
	{
		IEnumerable<IMember?> members = member switch
		{
			IProperty property => [property.Getter, property.Setter],
			IEvent @event => [@event.AddAccessor, @event.RemoveAccessor, @event.InvokeAccessor],
			_ => [member],
		};
		return members.OfType<IMember>();
	}

	private static List<Library> Read(GameLibraries libraries)
	{
		List<Library> result = [];
		foreach (string name in libraries.Names)
		{
			if (libraries.Find(name) is { } library)
			{
				result.Add(Library.Read(name, library));
			}
		}
		return result;
	}

	/// <summary>
	/// What the code of one assembly uses.
	/// </summary>
	private sealed class Library(string name, MetadataReader metadata)
	{
		private const byte GenericInstance = 0x15;

		/// <summary>
		/// The members in the code and the methods that use them, sorted. 0 is an attribute.
		/// </summary>
		private readonly List<(int Member, int User)> uses = [];

		public string Name { get; } = name;

		/// <summary>
		/// All texts in the code.
		/// </summary>
		public HashSet<string> Texts { get; } = new(StringComparer.Ordinal);

		public static Library Read(string name, MetadataFile file)
		{
			Library library = new(name, file.Metadata);
			foreach (MethodDefinitionHandle method in file.Metadata.MethodDefinitions)
			{
				int user = MetadataTokens.GetToken(method);
				foreach (EntityHandle operand in GeneratedMethods.ReadOperands(file, method))
				{
					library.uses.Add((MetadataTokens.GetToken(operand), user));
				}
			}
			foreach (CustomAttributeHandle handle in file.Metadata.CustomAttributes)
			{
				library.uses.Add((MetadataTokens.GetToken(file.Metadata.GetCustomAttribute(handle).Constructor), 0));
			}
			library.uses.Sort();
			for (UserStringHandle handle = file.Metadata.GetNextHandle(default(UserStringHandle)); !handle.IsNil; handle = file.Metadata.GetNextHandle(handle))
			{
				library.Texts.Add(file.Metadata.GetUserString(handle));
			}
			return library;
		}

		public bool HasOtherUser(int token, IReadOnlySet<int> self)
		{
			int index = uses.BinarySearch((token, int.MinValue));
			for (int i = index < 0 ? ~index : index; i < uses.Count && uses[i].Member == token; i++)
			{
				if (!self.Contains(uses[i].User))
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>
		/// Finds references by name. That does not tell overloads apart, so it can find too many.
		/// </summary>
		public IEnumerable<int> FindReferences(HashSet<string> names, ITypeDefinition type)
		{
			foreach (MemberReferenceHandle handle in metadata.MemberReferences)
			{
				MemberReference reference = metadata.GetMemberReference(handle);
				if (names.Contains(metadata.GetString(reference.Name)) && IsType(reference.Parent, type))
				{
					yield return MetadataTokens.GetToken(handle);
				}
			}
		}

		private bool IsType(EntityHandle handle, ITypeDefinition type)
		{
			if (handle.Kind is HandleKind.TypeSpecification)
			{
				BlobReader reader = metadata.GetBlobReader(metadata.GetTypeSpecification((TypeSpecificationHandle)handle).Signature);
				if (reader.RemainingBytes < 3 || reader.ReadByte() != GenericInstance)
				{
					return false;
				}
				reader.ReadByte();
				handle = reader.ReadTypeHandle();
			}
			StringHandle found = handle.Kind switch
			{
				HandleKind.TypeDefinition => metadata.GetTypeDefinition((TypeDefinitionHandle)handle).Name,
				HandleKind.TypeReference => metadata.GetTypeReference((TypeReferenceHandle)handle).Name,
				_ => default,
			};
			return !found.IsNil && metadata.StringComparer.Equals(found, type.MetadataName);
		}
	}
}
