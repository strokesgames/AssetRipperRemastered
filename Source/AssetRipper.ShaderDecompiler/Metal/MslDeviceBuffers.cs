using AssetRipper.ShaderDecompiler.Metal.Syntax;
using AssetRipper.SourceGenerated.Extensions.Enums.Shader;
using System.Globalization;

namespace AssetRipper.ShaderDecompiler.Metal;

/// <summary>
/// Reads the <c>device</c> buffer parameters of an entry function, which HLSL declares as structured buffers and byte address
/// buffers or their read-write forms.
/// </summary>
/// <remarks>
/// <para>
/// HLSLcc passes a structured buffer as a pointer to its elements, each a struct of 32-bit words:
/// <c>device _Buffer_Type *_Buffer</c> with <c>uint value[n]</c>, read as <c>_Buffer[i].value[j]</c>. It passes a raw buffer as
/// a pointer to its words, <c>device uint *_Buffer</c>.
/// </para>
/// <para>
/// SPIRV-Cross passes a reference to a struct whose only member is the runtime array of elements:
/// <c>device type_RWStructuredBuffer_v4float&amp; _Buffer</c> with <c>float4 _m0[1]</c>, read as <c>_Buffer._m0[i]</c>. DXC
/// names the struct of a raw buffer <c>type_ByteAddressBuffer</c> or <c>type_RWByteAddressBuffer</c>; its elements are words.
/// </para>
/// <para>
/// A <c>const device</c> buffer is read-only. Direct3D shares the registers of a pixel shader's read-write resources with its
/// render targets, and scripts bind them by register, so their Metal binding index is declared as the register; the original
/// program numbers them the same way when it declares them after the render targets, as Unity's random write targets require.
/// </para>
/// </remarks>
internal static class MslDeviceBuffers
{
	/// <summary>
	/// The suffix HLSLcc gives the counter of a buffer.
	/// </summary>
	public const string CounterSuffix = "_counter";

	/// <summary>
	/// Reads the device buffer <paramref name="parameter"/> into the buffers of <paramref name="context"/>, or reports it.
	/// </summary>
	public static void Read(MslStageContext context, MslParameter parameter)
	{
		MslTypeReference reference = parameter.Type;
		MslType type = context.ResolveType(reference);
		string mslName = parameter.Name;
		string name = MslStageContext.GetSafeName(mslName);
		bool writable = !reference.IsConst;
		int register = writable ? GetRegister(context, parameter.Declarator.GetAttribute("buffer")) : -1;
		context.RequiresShaderModel5 = true;
		if (reference.PointerDepth > 0 && reference.Name is "atomic_uint" or "atomic_int" && mslName.EndsWith(CounterSuffix, StringComparison.Ordinal))
		{
			// HLSLcc passes the hidden counter of an append, consume or counter buffer as its own atomic.
			context.Counters[mslName] = MslStageContext.GetSafeName(mslName[..^CounterSuffix.Length]);
			return;
		}
		if (reference.PointerDepth > 0)
		{
			if (type.Kind == MslTypeKind.Struct)
			{
				context.RequestStruct(type.Name);
				context.Buffers[mslName] = new MslBufferBinding(name, MslBufferKind.StructuredBuffer, type.Name, string.Empty, 0, writable, null, register);
			}
			else if (IsWord(type))
			{
				context.Buffers[mslName] = new MslBufferBinding(name, MslBufferKind.RawBuffer, string.Empty, string.Empty, 0, writable, type, register);
			}
			else
			{
				context.ReportUnsupported($"device buffer {mslName} of type {reference}");
			}
			return;
		}
		if (type.Kind == MslTypeKind.Struct && TryGetRuntimeArray(context, type.Name, out string? member, out MslType? element))
		{
			if (type.Name.Contains("ByteAddressBuffer", StringComparison.Ordinal) && IsWord(element))
			{
				context.Buffers[mslName] = new MslBufferBinding(name, MslBufferKind.RawBuffer, type.Name, member, 0, writable, element, register);
				return;
			}
			if (element.Kind == MslTypeKind.Struct)
			{
				context.RequestStruct(element.Name);
			}
			else if (!element.IsNumeric)
			{
				context.ReportUnsupported($"device buffer {mslName} of {element} elements");
				return;
			}
			context.Buffers[mslName] = new MslBufferBinding(name, MslBufferKind.StructuredBuffer, type.Name, member, 0, writable, element, register);
			return;
		}
		context.ReportUnsupported($"device buffer {mslName} of type {reference}");
	}

	/// <summary>
	/// The HLSL declaration of a structured or raw buffer.
	/// </summary>
	public static string Declare(MslStageContext context, MslBufferBinding buffer, int register)
	{
		string binding = register >= 0 ? $" : register(u{register.ToString(CultureInfo.InvariantCulture)})" : string.Empty;
		string prefix = buffer.IsWritable ? "RW" : string.Empty;
		if (buffer.Kind == MslBufferKind.RawBuffer)
		{
			return $"{prefix}ByteAddressBuffer {buffer.Name}{binding};";
		}
		string element = buffer.Element is null ? buffer.StructName : context.GetHlslTypeName(buffer.Element);
		return $"{prefix}StructuredBuffer<{element}> {buffer.Name}{binding};";
	}

	/// <summary>
	/// The UAV register of a read-write resource of a fragment program or a compute kernel: its Metal binding index, or -1 in
	/// other stages.
	/// </summary>
	/// <remarks>
	/// Unity's Metal compiler gives each view of a kernel the binding index of its u# register in the Direct3D program, in the
	/// buffer or texture space the view belongs to, and numbers the other buffers and textures after them.
	/// </remarks>
	public static int GetRegister(MslStageContext context, MslAttribute? binding)
	{
		if (context.Stage != ShaderType.Fragment && !context.IsKernel || binding is null)
		{
			return -1;
		}
		return int.TryParse(binding.Argument, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) ? index : -1;
	}

	/// <summary>
	/// Gives each read-write resource of a fragment program its requested register, or the lowest free one from 1 when the
	/// request is 0, which belongs to the first render target, or taken by another resource.
	/// </summary>
	/// <param name="requests">The resource keys and their requested registers.</param>
	/// <param name="first">The first register the resources can have: 1 in fragment programs, 0 in compute kernels, which have
	/// no render targets.</param>
	public static Dictionary<string, int> AssignRegisters(IEnumerable<(string Key, int Register)> requests, int first = 1)
	{
		Dictionary<string, int> result = new(StringComparer.Ordinal);
		HashSet<int> taken = [];
		List<string> pending = [];
		foreach ((string key, int register) in requests.OrderBy(r => r.Register))
		{
			if (register >= first && taken.Add(register))
			{
				result[key] = register;
			}
			else
			{
				pending.Add(key);
			}
		}
		int next = first;
		foreach (string key in pending)
		{
			while (taken.Contains(next))
			{
				next++;
			}
			taken.Add(next);
			result[key] = next;
		}
		return result;
	}

	/// <summary>
	/// Whether <paramref name="type"/> is a 32-bit scalar, the word of a raw buffer.
	/// </summary>
	private static bool IsWord(MslType type)
	{
		return type.Kind == MslTypeKind.Scalar && type.Scalar is MslScalarType.UInt or MslScalarType.Int or MslScalarType.Float;
	}

	/// <summary>
	/// Whether struct <paramref name="structName"/> is SPIRV-Cross's wrapper of a runtime array: one member that is an array.
	/// </summary>
	private static bool TryGetRuntimeArray(MslStageContext context, string structName, [NotNullWhen(true)] out string? member, [NotNullWhen(true)] out MslType? element)
	{
		member = null;
		element = null;
		if (!context.Structs.TryGetValue(structName, out MslStructDeclaration? declaration) || declaration.Members.Count != 1 || declaration.Members[0].Declarators.Count != 1)
		{
			return false;
		}
		MslDeclarationStatement statement = declaration.Members[0];
		MslDeclarator declarator = statement.Declarators[0];
		MslType type = context.GetDeclaredType(statement.Type, declarator);
		if (type.Kind != MslTypeKind.Array || type.Element is null)
		{
			return false;
		}
		member = declarator.Name;
		element = type.Element;
		return true;
	}
}
