using AssetRipper.ShaderDecompiler.Usil;

namespace AssetRipper.ShaderDecompiler.Hlsl.Naming;

/// <summary>
/// The struct member one component of an input or output register belongs to.
/// </summary>
/// <param name="Expression">The member as the function reads or writes it, such as <c>i.uv</c>.</param>
/// <param name="Name">The member's name, such as <c>uv</c>.</param>
/// <param name="Component">The member component the register component is.</param>
/// <param name="Width">The number of components of the member.</param>
/// <param name="Kind">The member's component type.</param>
/// <param name="CanAccessDirectly">Whether the function may read or write the member in place of the register; false for
/// members whose value is not the register's bits, such as a <c>bool</c> facing flag.</param>
internal sealed record class HlslMemberLane(string Expression, string Name, int Component, int Width, UsilValueKind Kind, bool CanAccessDirectly);
