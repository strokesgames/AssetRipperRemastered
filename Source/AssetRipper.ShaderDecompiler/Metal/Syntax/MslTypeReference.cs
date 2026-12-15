namespace AssetRipper.ShaderDecompiler.Metal.Syntax;

/// <summary>
/// A type as written in MSL source, such as <c>constant UnityPerDraw_Type&amp;</c> or <c>texture2d&lt;float, access::sample&gt;</c>.
/// </summary>
/// <param name="Name">The type name, with any namespace (<c>metal::</c> is removed).</param>
/// <param name="TemplateArguments">The template arguments; a value argument such as <c>4</c> or <c>access::sample</c> is stored as a name.</param>
/// <param name="AddressSpace">The address space qualifier (<c>constant</c>, <c>device</c>, <c>thread</c>, <c>threadgroup</c>), or empty.</param>
/// <param name="IsConst">Whether the type is const qualified.</param>
/// <param name="PointerDepth">The number of <c>*</c> declarators.</param>
/// <param name="IsReference">Whether the type is a reference.</param>
internal sealed record class MslTypeReference(string Name, IReadOnlyList<MslTypeReference> TemplateArguments, string AddressSpace, bool IsConst, int PointerDepth, bool IsReference)
{
	/// <summary>
	/// Creates a plain named type.
	/// </summary>
	public static MslTypeReference Named(string name)
	{
		return new(name, [], string.Empty, false, 0, false);
	}

	/// <inheritdoc/>
	public override string ToString()
	{
		string text = TemplateArguments.Count > 0 ? $"{Name}<{string.Join(", ", TemplateArguments)}>" : Name;
		if (AddressSpace.Length > 0)
		{
			text = $"{AddressSpace} {text}";
		}
		if (IsConst)
		{
			text = $"const {text}";
		}
		return text + new string('*', PointerDepth) + (IsReference ? "&" : string.Empty);
	}
}

/// <summary>
/// An MSL attribute such as <c>[[ buffer(0) ]]</c> or <c>[[ position ]]</c>.
/// </summary>
/// <param name="Name">The attribute name, such as <c>buffer</c>.</param>
/// <param name="Arguments">The comma-separated arguments as text with the whitespace removed.</param>
internal sealed record class MslAttribute(string Name, IReadOnlyList<string> Arguments)
{
	/// <summary>
	/// The first argument, or an empty string.
	/// </summary>
	public string Argument => Arguments.Count > 0 ? Arguments[0] : string.Empty;

	/// <inheritdoc/>
	public override string ToString()
	{
		return Arguments.Count > 0 ? $"{Name}({string.Join(", ", Arguments)})" : Name;
	}
}
