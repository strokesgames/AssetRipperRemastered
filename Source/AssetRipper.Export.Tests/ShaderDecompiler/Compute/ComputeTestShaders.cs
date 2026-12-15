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
/// Builds compute shader assets the way a Unity 2022.3 build stores them.
/// </summary>
internal static class ComputeTestShaders
{
	/// <summary>
	/// The Unity version of the built assets.
	/// </summary>
	public static readonly UnityVersion Version = new(2022, 3, 62);

	/// <summary>
	/// A kernel program to store: its code, the keyword sets that select it, and its bindings.
	/// </summary>
	/// <param name="Code">The compiled kernel.</param>
	/// <param name="KeywordSets">The keyword set keys, keyword names separated by spaces.</param>
	/// <param name="Globals">The <c>$Globals</c> members: name, type (0 float, 5 uint), columns and offset.</param>
	/// <param name="Views">The unordered access views: name, register and texture dimension (-1 for buffers).</param>
	public sealed record class Program(byte[] Code, string[] KeywordSets, (string Name, int Type, int Columns, int Offset)[] Globals, (string Name, int Register, int Dimension)[] Views);

	/// <summary>
	/// Creates a compute shader with one variant for <paramref name="renderer"/> and one kernel per entry of <paramref name="kernels"/>.
	/// </summary>
	public static IComputeShader Create(ProcessedAssetCollection collection, string name, int renderer, params (string Name, Program[] Programs, string[] LocalKeywords)[] kernels)
	{
		IComputeShader shader = collection.CreateComputeShader();
		shader.Name = name;
		IComputeShaderVariant variant = shader.Variants!.AddNew();
		variant.TargetRenderer = renderer;
		foreach ((string kernelName, Program[] programs, string[] localKeywords) in kernels)
		{
			IComputeShaderKernelParent parent = variant.KernelParents!.AddNew();
			parent.Name_R = kernelName;
			foreach (string keyword in localKeywords)
			{
				parent.LocalKeywords!.Add(keyword);
			}
			for (int i = 0; i < programs.Length; i++)
			{
				Program program = programs[i];
				IComputeShaderKernel kernel = parent.UniqueVariants!.AddNew();
				kernel.Code = program.Code;
				kernel.ThreadGroupSize!.Add(8);
				kernel.ThreadGroupSize.Add(8);
				kernel.ThreadGroupSize.Add(1);
				foreach (string keywords in program.KeywordSets)
				{
					AssetPair<Utf8String, uint> pair = parent.VariantIndices!.AddNew();
					pair.Key = keywords;
					pair.Value = (uint)i;
				}
				if (program.Globals.Length > 0)
				{
					IComputeShaderCB layout = variant.ConstantBuffers.AddNew();
					layout.Name_R_Utf8String = "$Globals";
					layout.ByteSize = program.Globals.Max(g => g.Offset + g.Columns * 4 + 15) & ~15;
					foreach ((string globalName, int type, int columns, int offset) in program.Globals)
					{
						IComputeShaderParam parameter = layout.Params.AddNew();
						parameter.Name_R_Utf8String = globalName;
						parameter.Type = type;
						parameter.RowCount_UInt32 = 1;
						parameter.ColCount_UInt32 = (uint)columns;
						parameter.Offset_UInt32 = (uint)offset;
					}
					IComputeShaderResource binding = kernel.Cbs.AddNew();
					binding.Name_R_Utf8String = "$Globals";
					binding.BindPoint = 0;
					binding.TexDimension = -1;
					kernel.CbVariantIndices!.Add((uint)(variant.ConstantBuffers.Count - 1));
				}
				foreach ((string viewName, int register, int dimension) in program.Views)
				{
					IComputeShaderResource view = kernel.OutBuffers.AddNew();
					view.Name_R_Utf8String = viewName;
					view.BindPoint = register;
					view.TexDimension = dimension;
					view.SamplerBindPoint = -1;
				}
			}
		}
		return shader;
	}
}
