using AssetRipper.Assets.Collections;
using AssetRipper.Assets.Generics;
using AssetRipper.Primitives;
using AssetRipper.SourceGenerated.Classes.ClassID_72;
using AssetRipper.SourceGenerated.Extensions;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderCB;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderKernel;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderKernelParent;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderParam;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderResource;
using AssetRipper.SourceGenerated.Subclasses.ComputeShaderVariant;

namespace AssetRipper.Export.Tests.ShaderDecompiler.Compute;

/// <summary>
/// Builds compute shader assets the way Unity builds store them.
/// </summary>
/// <remarks>
/// The layout follows the collection's version: since 2022.1 a kernel has a list of unique programs and a map from keyword
/// set to program index, from 2020.1 to 2021 a map from keyword set to program, and before 2020.1 a variant has one program
/// per kernel and no keywords.
/// </remarks>
internal static class ComputeTestShaders
{
	/// <summary>
	/// The Unity version of the built assets.
	/// </summary>
	public static readonly UnityVersion Version = new(2022, 3, 62);

	/// <summary>
	/// A version that stores a map from keyword set to program.
	/// </summary>
	public static readonly UnityVersion VariantMapVersion = new(2020, 3, 48);

	/// <summary>
	/// A version that stores one program per kernel.
	/// </summary>
	public static readonly UnityVersion KernelListVersion = new(2019, 4, 40);

	/// <summary>
	/// A kernel program to store: its code, the keyword sets that select it, and its bindings.
	/// </summary>
	/// <param name="Code">The compiled kernel.</param>
	/// <param name="KeywordSets">The keyword set keys, keyword names separated by spaces.</param>
	/// <param name="Globals">The <c>$Globals</c> members: name, type (0 float, 5 uint), columns and offset.</param>
	/// <param name="Views">The unordered access views: name, register and texture dimension (-1 for buffers).</param>
	/// <param name="GlobalsName">The name Unity gives the globals' constant buffer: <c>$Globals</c>, or <c>CGlobals</c> on Vulkan.</param>
	/// <param name="GlobalsBindPoint">The binding of the globals' constant buffer.</param>
	/// <param name="Buffers">The read-only buffers: name and binding.</param>
	/// <param name="Textures">The textures: name and binding.</param>
	/// <param name="ThreadGroupSize">The thread group size Unity records.</param>
	public sealed record class Program(byte[] Code, string[] KeywordSets, (string Name, int Type, int Columns, int Offset)[] Globals, (string Name, int Register, int Dimension)[] Views,
		string GlobalsName = "$Globals", int GlobalsBindPoint = 0, (string Name, int BindPoint)[]? Buffers = null, (string Name, int BindPoint)[]? Textures = null, int[]? ThreadGroupSize = null);

	/// <summary>
	/// Creates a compute shader with one variant for <paramref name="renderer"/> and one kernel per entry of <paramref name="kernels"/>.
	/// </summary>
	public static IComputeShader Create(ProcessedAssetCollection collection, string name, int renderer, params (string Name, Program[] Programs, string[] LocalKeywords)[] kernels)
	{
		IComputeShader shader = collection.CreateComputeShader();
		shader.Name = name;
		AddVariant(shader, renderer, kernels);
		return shader;
	}

	/// <summary>
	/// Adds a variant for <paramref name="renderer"/> with one kernel per entry of <paramref name="kernels"/>, as builds for several
	/// graphics APIs store them.
	/// </summary>
	public static void AddVariant(IComputeShader shader, int renderer, params (string Name, Program[] Programs, string[] LocalKeywords)[] kernels)
	{
		IComputeShaderVariant variant = shader.Variants!.AddNew();
		variant.TargetRenderer = renderer;
		foreach ((string kernelName, Program[] programs, string[] localKeywords) in kernels)
		{
			if (!variant.Has_KernelParents())
			{
				if (programs.Length != 1 || programs[0].KeywordSets is not [""])
				{
					throw new ArgumentException("Before Unity 2020.1 a kernel has exactly one program and no keywords.", nameof(kernels));
				}
				IComputeShaderKernel kernel = variant.Kernels!.AddNew();
				SetName(kernel, kernelName);
				Fill(variant, kernel, programs[0]);
				continue;
			}
			IComputeShaderKernelParent parent = variant.KernelParents!.AddNew();
			parent.Name_R = kernelName;
			foreach (string keyword in localKeywords)
			{
				parent.LocalKeywords!.Add(keyword);
			}
			for (int i = 0; i < programs.Length; i++)
			{
				Program program = programs[i];
				if (parent.Has_UniqueVariants())
				{
					IComputeShaderKernel kernel = parent.UniqueVariants!.AddNew();
					Fill(variant, kernel, program);
					foreach (string keywords in program.KeywordSets)
					{
						AssetPair<Utf8String, uint> pair = parent.VariantIndices!.AddNew();
						pair.Key = keywords;
						pair.Value = (uint)i;
					}
				}
				else
				{
					// Each keyword set stores its own copy of the program.
					foreach (string keywords in program.KeywordSets)
					{
						AccessPairBase<Utf8String, IComputeShaderKernel> pair = parent.VariantMap!.AddNew();
						pair.Key = keywords;
						Fill(variant, pair.Value, program);
					}
				}
			}
		}
	}

	private static void Fill(IComputeShaderVariant variant, IComputeShaderKernel kernel, Program program)
	{
		kernel.Code = program.Code;
		if (kernel.Has_ThreadGroupSize())
		{
			foreach (int size in program.ThreadGroupSize ?? [8, 8, 1])
			{
				kernel.ThreadGroupSize!.Add((uint)size);
			}
		}
		if (program.Globals.Length > 0)
		{
			IComputeShaderCB layout = variant.ConstantBuffers.AddNew();
			SetName(layout, program.GlobalsName);
			layout.ByteSize = program.Globals.Max(g => g.Offset + g.Columns * 4 + 15) & ~15;
			foreach ((string globalName, int type, int columns, int offset) in program.Globals)
			{
				IComputeShaderParam parameter = layout.Params.AddNew();
				SetName(parameter, globalName);
				parameter.Type = type;
				if (parameter.Has_RowCount_UInt32())
				{
					parameter.RowCount_UInt32 = 1;
					parameter.ColCount_UInt32 = (uint)columns;
					parameter.Offset_UInt32 = (uint)offset;
				}
				else
				{
					parameter.RowCount_Int32 = 1;
					parameter.ColCount_Int32 = columns;
					parameter.Offset_Int32 = offset;
				}
			}
			IComputeShaderResource binding = kernel.Cbs.AddNew();
			SetName(binding, program.GlobalsName);
			binding.BindPoint = program.GlobalsBindPoint;
			if (binding.Has_TexDimension())
			{
				binding.TexDimension = -1;
			}
			if (kernel.Has_CbVariantIndices())
			{
				kernel.CbVariantIndices!.Add((uint)(variant.ConstantBuffers.Count - 1));
			}
		}
		foreach ((string bufferName, int bindPoint) in program.Buffers ?? [])
		{
			IComputeShaderResource buffer = kernel.InBuffers.AddNew();
			SetName(buffer, bufferName);
			buffer.BindPoint = bindPoint;
		}
		foreach ((string textureName, int bindPoint) in program.Textures ?? [])
		{
			IComputeShaderResource texture = kernel.Textures.AddNew();
			SetName(texture, textureName);
			texture.BindPoint = bindPoint;
			if (texture.Has_TexDimension())
			{
				texture.TexDimension = 2;
			}
			if (texture.Has_SamplerBindPoint())
			{
				texture.SamplerBindPoint = -1;
			}
		}
		foreach ((string viewName, int register, int dimension) in program.Views)
		{
			IComputeShaderResource view = kernel.OutBuffers.AddNew();
			SetName(view, viewName);
			view.BindPoint = register;
			if (view.Has_TexDimension())
			{
				view.TexDimension = dimension;
			}
			if (view.Has_SamplerBindPoint())
			{
				view.SamplerBindPoint = -1;
			}
		}
	}

	private static void SetName(IComputeShaderKernel kernel, string name)
	{
		if (kernel.Has_Name_R_Utf8String())
		{
			kernel.Name_R_Utf8String = name;
		}
		else
		{
			kernel.Name_R_FastPropertyName!.Name = name;
		}
	}

	private static void SetName(IComputeShaderResource resource, string name)
	{
		if (resource.Has_Name_R_Utf8String())
		{
			resource.Name_R_Utf8String = name;
		}
		else
		{
			resource.Name_R_FastPropertyName!.Name = name;
		}
	}

	private static void SetName(IComputeShaderCB buffer, string name)
	{
		if (buffer.Has_Name_R_Utf8String())
		{
			buffer.Name_R_Utf8String = name;
		}
		else
		{
			buffer.Name_R_FastPropertyName!.Name = name;
		}
	}

	private static void SetName(IComputeShaderParam parameter, string name)
	{
		if (parameter.Has_Name_R_Utf8String())
		{
			parameter.Name_R_Utf8String = name;
		}
		else
		{
			parameter.Name_R_FastPropertyName!.Name = name;
		}
	}
}
