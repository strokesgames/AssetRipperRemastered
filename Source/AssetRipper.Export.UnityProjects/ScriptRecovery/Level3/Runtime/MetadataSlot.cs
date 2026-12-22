using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Engine;
using AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Terms;

namespace AssetRipper.Export.UnityProjects.ScriptRecovery.Level3.Runtime;

/// <summary>
/// What a global variable of the generated code points to once its metadata usage is loaded.
/// </summary>
internal sealed class MetadataSlot
{
	private readonly TermKind kind;
	private readonly object target;

	private MetadataSlot(TermKind kind, object target)
	{
		this.kind = kind;
		this.target = target;
	}

	/// <summary>
	/// A slot with a class (<c>Il2CppClass*</c>).
	/// </summary>
	public static MetadataSlot ForClass(ManagedType type)
	{
		return new MetadataSlot(TermKind.TypeHandle, type);
	}

	/// <summary>
	/// A slot with a type (<c>Il2CppType*</c>).
	/// </summary>
	public static MetadataSlot ForType(ManagedType type)
	{
		return new MetadataSlot(TermKind.TypeToken, type);
	}

	/// <summary>
	/// A slot with a method (<c>MethodInfo*</c>).
	/// </summary>
	public static MetadataSlot ForMethod(ManagedMethod method)
	{
		return new MetadataSlot(TermKind.MethodHandle, method);
	}

	/// <summary>
	/// A slot with a field (<c>FieldInfo*</c>).
	/// </summary>
	public static MetadataSlot ForField(ManagedField field)
	{
		return new MetadataSlot(TermKind.FieldHandle, field);
	}

	/// <summary>
	/// A slot with a string literal (<c>Il2CppString*</c>).
	/// </summary>
	public static MetadataSlot ForString(string text)
	{
		return new MetadataSlot(TermKind.StringLiteral, text);
	}

	/// <summary>
	/// The value that the code reads from the slot, as a term of a method.
	/// </summary>
	public Term ToTerm(TermFactory terms)
	{
		return kind switch
		{
			TermKind.TypeHandle => terms.TypeHandle((ManagedType)target),
			TermKind.TypeToken => terms.TypeToken((ManagedType)target),
			TermKind.MethodHandle => terms.MethodHandle((ManagedMethod)target),
			TermKind.FieldHandle => terms.FieldHandle((ManagedField)target),
			_ => terms.StringLiteral((string)target),
		};
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		return $"{kind} {target}";
	}
}
