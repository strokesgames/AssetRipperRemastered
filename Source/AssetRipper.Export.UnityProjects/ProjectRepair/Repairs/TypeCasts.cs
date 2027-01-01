using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.Syntax;
using ICSharpCode.Decompiler.Semantics;
using ICSharpCode.Decompiler.TypeSystem;

namespace AssetRipper.Export.UnityProjects.ProjectRepair.Repairs;

/// <summary>
/// Writes conversions that the decompiler left out because C# makes them by itself, or that it did not see.
/// </summary>
internal static class TypeCasts
{
	/// <summary>
	/// Casts an expression to the type that the code around it wants.
	/// </summary>
	/// <param name="expression">The expression.</param>
	/// <param name="target">The type.</param>
	/// <param name="isCertain">
	/// Whether the compiler says that this cast exists. Then it knows another type for the expression than the decompiler, for example
	/// because a method of the editor returns another type than the one of the game. It is only written if it cannot call an operator: a
	/// conversion between structures that the code of the game does not have would change the value.
	/// </param>
	/// <returns>Whether there is a cast now. There is none if the type is right already, or if a cast would change the value.</returns>
	public static bool TryCast(Expression expression, IType target, bool isCertain = false)
	{
		if (!TypeNames.CanName(target) || target.Kind is TypeKind.Void or TypeKind.ByReference)
		{
			return false;
		}
		if (GetLeftOutOperator(expression) is { } conversion)
		{
			// The value goes through a method of the game or of Unity, such as the one that makes a RenderTargetIdentifier of a texture.
			IType source = conversion.Parameters[0].Type;
			if (!TypeNames.CanName(source))
			{
				return false;
			}
			expression.RemoveAnnotations<ImplicitConversionAnnotation>();
			RepairNodes.Wrap(expression, value => Cast(conversion.ReturnType, NeedsCast(value, source) ? Cast(source, value) : value));
			return true;
		}
		if (isCertain && (TypeNames.IsObject(target) || IsNumber(target) || target.Kind.IsAnyPointer()))
		{
			RepairNodes.Wrap(expression, value => Cast(target, value));
			return true;
		}
		if (!NeedsCast(expression, target))
		{
			return false;
		}
		IType type = GetType(expression);
		if (HasNoTypeOfItsOwn(expression) || HasImplicitConversion(type, target) || IsNumber(type) && IsNumber(target) || type.Kind.IsAnyPointer() && target.Kind.IsAnyPointer())
		{
			RepairNodes.Wrap(expression, value => Cast(target, value));
			return true;
		}
		if (!TypeNames.IsObject(type) || !TypeNames.IsObject(target))
		{
			// A cast between structures does not exist, or it runs code.
			return false;
		}
		RepairNodes.Wrap(expression, value => Cast(target, AreUnrelated(type, target) ? CastToObject(value) : value));
		return true;
	}

	/// <summary>
	/// Whether C# refuses a cast between two types, although an object can have both as far as IL knows. A cast to <see cref="object"/> in
	/// between is all that it needs.
	/// </summary>
	public static bool AreUnrelated(IType type, IType target)
	{
		if (!TypeNames.IsObject(type) || !TypeNames.IsObject(target) || type.IsKnownType(KnownTypeCode.Object) || target.IsKnownType(KnownTypeCode.Object))
		{
			return false;
		}
		if (type.Kind is TypeKind.TypeParameter || target.Kind is TypeKind.TypeParameter)
		{
			return !TypeNames.AreSame(type, target);
		}
		return !IsBase(type, target) && !IsBase(target, type)
			&& !(type.Kind is TypeKind.Interface && target.GetDefinition() is { IsSealed: false })
			&& !(target.Kind is TypeKind.Interface && type.GetDefinition() is { IsSealed: false });
	}

	/// <summary>
	/// Casts a value to <see cref="object"/>, after which C# allows a cast to every class.
	/// </summary>
	public static Expression CastToObject(Expression value)
	{
		return Cast(new PrimitiveType("object"), null, value);
	}

	/// <summary>
	/// The type that the decompiler has found for an expression, or an unknown one.
	/// </summary>
	public static IType GetType(Expression expression)
	{
		return expression.GetResolveResult().Type;
	}

	/// <summary>
	/// The conversion operator that the code of the game calls for an expression and that the source does not show, or null.
	/// </summary>
	private static IMethod? GetLeftOutOperator(Expression expression)
	{
		return expression.Annotation<ImplicitConversionAnnotation>()?.ConversionResolveResult.Conversion is { IsUserDefined: true, Method: { Parameters.Count: 1 } method } ? method : null;
	}

	private static Expression Cast(IType type, Expression value)
	{
		return Cast(TypeNames.Create(type), type, value);
	}

	private static Expression Cast(AstType written, IType? type, Expression value)
	{
		CastExpression cast = new(written, value);
		if (type is not null)
		{
			cast.AddAnnotation(new ResolveResult(type));
		}
		return cast;
	}

	private static bool NeedsCast(Expression expression, IType target)
	{
		return HasNoTypeOfItsOwn(expression)
			|| GetType(expression) is { Kind: not (TypeKind.Unknown or TypeKind.None) } type && !TypeNames.AreSame(type, target);
	}

	/// <summary>
	/// Whether an expression only gets its type from the code around it.
	/// </summary>
	private static bool HasNoTypeOfItsOwn(Expression expression)
	{
		return expression is NullReferenceExpression or DefaultValueExpression { Type: null } or LambdaExpression or AnonymousMethodExpression
			|| expression.GetResolveResult() is MethodGroupResolveResult;
	}

	private static bool HasImplicitConversion(IType type, IType target)
	{
		return target.IsKnownType(KnownTypeCode.Object) && !type.IsByRefLike && !type.Kind.IsAnyPointer() || IsBase(target, type);
	}

	/// <summary>
	/// Whether a type is a base type or interface of another one.
	/// </summary>
	private static bool IsBase(IType type, IType derived)
	{
		return derived.Kind is not TypeKind.TypeParameter && derived.GetAllBaseTypes().Any(baseType => baseType.GetDefinition() is { } definition && definition.Equals(type.GetDefinition()));
	}

	private static bool IsNumber(IType type)
	{
		return type.Kind is TypeKind.Enum or TypeKind.NInt or TypeKind.NUInt || type.GetDefinition()?.KnownTypeCode is
			KnownTypeCode.Char or KnownTypeCode.SByte or KnownTypeCode.Byte or KnownTypeCode.Int16 or KnownTypeCode.UInt16
			or KnownTypeCode.Int32 or KnownTypeCode.UInt32 or KnownTypeCode.Int64 or KnownTypeCode.UInt64
			or KnownTypeCode.Single or KnownTypeCode.Double;
	}
}
