using System.Numerics;

namespace AssetRipper.Export.Modules.Models.Characters.Clips;

/// <summary>
/// One of the things that decide whether two objects can share their animations, see <see cref="AnimatedObject.GetKeyParts"/>.
/// </summary>
/// <param name="Subject">What the part is about, for example a clip.</param>
/// <param name="PathHash">The path of the object that it is about.</param>
/// <param name="Value">A value of the rest pose, when the keys depend on it.</param>
internal readonly record struct AnimationKeyPart(object Subject, uint PathHash = 0, Vector4 Value = default);
