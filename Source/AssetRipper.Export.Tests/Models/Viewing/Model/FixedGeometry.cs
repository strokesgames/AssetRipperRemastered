using AssetRipper.Export.Modules.Models.Viewing;
using AssetRipper.SourceGenerated.Extensions;
using System.Numerics;

namespace AssetRipper.Export.Tests.Models.Viewing.Model;

/// <summary>
/// A mesh for a test, or one that cannot be read.
/// </summary>
/// <param name="Name">The name for messages.</param>
/// <param name="Data">The mesh, or null.</param>
internal sealed record class FixedGeometry(string Name, MeshData? Data) : GeometrySource
{
	public override string Name { get; } = Name;

	public override long EstimatedSize => 0;

	public override (Vector3 Center, Vector3 Extent) EstimatedBounds => default;

	public override bool TryRead(out MeshData data)
	{
		data = Data ?? throw new InvalidDataException("Simulated failure.");
		return true;
	}
}
