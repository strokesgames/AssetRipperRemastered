using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.CSharp.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.Scripts;

/// <summary>
/// Declares decompiled overrides with the accessibility the C# compiler requires, so they do not cause error CS0507.
/// </summary>
/// <remarks>
/// The usual case is <c>protected internal override</c> on a member that Netcode for GameObjects or Mirror added
/// to a game class, which overrides a <c>protected internal</c> member of the package's assembly and becomes <c>protected override</c>.
/// See <see cref="OverrideAccessibility"/> for the rules. A declaration is only changed when the compiler would reject it.
/// </remarks>
internal sealed class OverrideAccessibilityTransform : IAstTransform
{
	private readonly Func<string, bool> isDecompiledAssembly;

	/// <param name="isDecompiledAssembly">Whether an assembly, by name, is exported as source decompiled with this transform.</param>
	public OverrideAccessibilityTransform(Func<string, bool> isDecompiledAssembly)
	{
		this.isDecompiledAssembly = isDecompiledAssembly;
	}

	public void Run(AstNode rootNode, TransformContext context)
	{
		IModule mainModule = context.TypeSystem.MainModule;
		OverrideAccessibility rules = new(module => module == mainModule || isDecompiledAssembly(module.AssemblyName));
		bool privateProtected = context.Settings.IntroducePrivateProtectedAccessibility;
		// Changing modifiers changes the children of a declaration, so the declarations are collected first.
		foreach (EntityDeclaration declaration in rootNode.DescendantsAndSelf.OfType<EntityDeclaration>().Where(d => d.HasModifier(Modifiers.Override)).ToList())
		{
			if (declaration is PropertyDeclaration or IndexerDeclaration)
			{
				if (declaration.GetSymbol() is IProperty property)
				{
					RewriteProperty(declaration, rules.GetPropertyAccessibility(property), privateProtected);
				}
			}
			else if (declaration is MethodDeclaration or EventDeclaration or CustomEventDeclaration)
			{
				if (declaration.GetSymbol() is IMember member
					&& rules.GetRequiredAccessibility(member) is { } required
					&& GetAccessibility(declaration.Modifiers) is { } current
					&& required != current
					&& CanWrite(required, privateProtected))
				{
					declaration.Modifiers = WithAccessibility(declaration.Modifiers, required);
				}
			}
		}
	}

	private static void RewriteProperty(EntityDeclaration declaration, PropertyAccessibility required, bool privateProtected)
	{
		if (GetAccessibility(declaration.Modifiers) is not { } current)
		{
			return;
		}
		(Accessor? getter, Accessor? setter, Expression? expressionBody) = declaration switch
		{
			PropertyDeclaration property => (property.Getter, property.Setter, property.ExpressionBody),
			IndexerDeclaration indexer => (indexer.Getter, indexer.Setter, indexer.ExpressionBody),
			_ => (null, null, null),
		};
		// The decompiler writes a getter-only property as an expression body when its getter has no modifier.
		bool hasGetter = getter is not null || expressionBody is not null;
		if (hasGetter != (required.Getter is not null) || (setter is null) != (required.Setter is null))
		{
			// The declaration does not have the accessors of the property in metadata, so it is left alone.
			return;
		}
		// An accessor without a modifier has the accessibility of its property.
		Accessibility? currentGetter = hasGetter ? GetAccessibility(getter?.Modifiers ?? Modifiers.None) ?? current : null;
		Accessibility? currentSetter = setter is null ? null : GetAccessibility(setter.Modifiers) ?? current;
		if (current == required.Property && currentGetter == required.Getter && currentSetter == required.Setter)
		{
			return;
		}
		if (!CanWrite(required.Property, privateProtected)
			|| (required.Getter is { } getterAccessibility && !CanWrite(getterAccessibility, privateProtected))
			|| (required.Setter is { } setterAccessibility && !CanWrite(setterAccessibility, privateProtected)))
		{
			return;
		}

		if (expressionBody is not null && required.Getter != required.Property)
		{
			// Only an accessor can have its own modifier, so the expression body becomes the body of a getter.
			getter = ToGetter(declaration, expressionBody);
		}
		declaration.Modifiers = WithAccessibility(declaration.Modifiers, required.Property);
		RewriteAccessor(getter, required.Getter, required.Property);
		RewriteAccessor(setter, required.Setter, required.Property);
	}

	/// <summary>
	/// Replaces the expression body of a property or indexer with a getter that returns the expression.
	/// </summary>
	private static Accessor ToGetter(EntityDeclaration declaration, Expression expressionBody)
	{
		// A node can only have one parent, so the expression leaves the declaration before it joins the getter.
		expressionBody.Remove();
		Accessor getter = new(AccessorKind.Getter);
		getter.Body = new BlockStatement(new ReturnStatement(expressionBody));
		if (declaration is PropertyDeclaration property)
		{
			property.Getter = getter;
		}
		else if (declaration is IndexerDeclaration indexer)
		{
			indexer.Getter = getter;
		}
		return getter;
	}

	private static void RewriteAccessor(Accessor? accessor, Accessibility? required, Accessibility property)
	{
		if (accessor is null || required is not { } accessibility)
		{
			return;
		}
		Modifiers modifiers = accessibility == property
			? accessor.Modifiers & ~Modifiers.VisibilityMask
			: WithAccessibility(accessor.Modifiers, accessibility);
		if (modifiers != accessor.Modifiers)
		{
			accessor.Modifiers = modifiers;
		}
	}

	/// <summary>
	/// Whether the decompiler's settings can write this accessibility. <c>private protected</c> needs C# 7.2.
	/// </summary>
	private static bool CanWrite(Accessibility accessibility, bool privateProtected)
	{
		return accessibility is not Accessibility.ProtectedAndInternal || privateProtected;
	}

	/// <summary>
	/// The accessibility that modifiers declare, or null when they declare none.
	/// </summary>
	private static Accessibility? GetAccessibility(Modifiers modifiers)
	{
		return (modifiers & Modifiers.VisibilityMask) switch
		{
			Modifiers.Public => Accessibility.Public,
			Modifiers.Protected | Modifiers.Internal => Accessibility.ProtectedOrInternal,
			Modifiers.Private | Modifiers.Protected => Accessibility.ProtectedAndInternal,
			Modifiers.Protected => Accessibility.Protected,
			Modifiers.Internal => Accessibility.Internal,
			Modifiers.Private => Accessibility.Private,
			_ => null,
		};
	}

	/// <summary>
	/// The modifiers with their accessibility replaced.
	/// </summary>
	private static Modifiers WithAccessibility(Modifiers modifiers, Accessibility accessibility)
	{
		Modifiers visibility = accessibility switch
		{
			Accessibility.Public => Modifiers.Public,
			Accessibility.ProtectedOrInternal => Modifiers.Protected | Modifiers.Internal,
			Accessibility.ProtectedAndInternal => Modifiers.Private | Modifiers.Protected,
			Accessibility.Protected => Modifiers.Protected,
			Accessibility.Internal => Modifiers.Internal,
			Accessibility.Private => Modifiers.Private,
			_ => modifiers & Modifiers.VisibilityMask,
		};
		return (modifiers & ~Modifiers.VisibilityMask) | visibility;
	}
}
