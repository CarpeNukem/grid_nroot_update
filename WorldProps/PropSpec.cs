using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace GridNrootUpdate.WorldProps;

/// <summary>What a prop is made of and what it stands on. One WorldProp per spec.</summary>
public sealed class PropSpec
{
    /// <summary>The Penumbra temporary mod's name, and the folder name for its files: unique to your plugin and prop, file-name safe.</summary>
    public required string Tag { get; init; }

    /// <summary>The temporary mod's priority (above the player's own mods for these paths).</summary>
    public int Priority { get; init; } = 97;

    /// <summary>The game folder the invented paths live in, e.g. the furnishing's own "bgcommon/hou/indoor/general/1189".</summary>
    public required string Folder { get; init; }

    /// <summary>
    /// The prefix of every file name. Change it whenever the files change ("myprop_v2_"): the game keeps files it has
    /// loaded by path, so a new build under the same names can show the old one until the game restarts.
    /// </summary>
    public required string Prefix { get; init; }

    /// <summary>Item ids (or HousingFurniture rows) of the furnishing the prop stands on.</summary>
    public required uint[] FurnitureIds { get; init; }

    /// <summary>The models by name ("table" loads table.mdl). They stand on the furnishing, unless <see cref="Poses"/> places them. The first one's loading is what hides the furnishing.</summary>
    public required string[] Models { get; init; }

    /// <summary>The textures by name ("kit_d" loads kit_d.tex.gz).</summary>
    public required string[] Textures { get; init; }

    /// <summary>The materials the models name ({Folder}/material/{Prefix}{Name}.mtrl), each with its three textures.</summary>
    public required PropMaterial[] Materials { get; init; }

    /// <summary>The vanilla material each material is copied from; its textures are swapped for the prop's own. Must take three textures: colour, normal, specular.</summary>
    public string MaterialTemplate { get; init; } = "bgcommon/hou/indoor/general/0120/material/fun_b0_m0120_0a.mtrl";

    /// <summary>bg.shpk g_EmissiveColor. Glow = this x diffuse^2 x the specular texture's alpha.</summary>
    public uint EmissiveConstant { get; init; } = 0x38A64362;

    public float Glow { get; init; } = 1f;

    /// <summary>Draw both sides of every face (needed when insides show: a bowl, the inside of a rail).</summary>
    public bool BothSides { get; init; } = true;

    /// <summary>Hide the furnishing's own model under the prop, once the prop has loaded.</summary>
    public bool HideFurnishing { get; init; } = true;

    /// <summary>Reads one of the prop's files by name: "table.mdl", "kit_d.tex.gz". Usually an embedded resource.</summary>
    public required Func<string, byte[]> Resource { get; init; }

    /// <summary>
    /// Where every model stands this frame, one pose per model in <see cref="Models"/>' order, in the furnishing's
    /// frame; or null, which stands them all at the furnishing. Asked every frame for every furnishing: do the maths
    /// for all the parts from one state, so parts that touch agree. A pose that hasn't changed costs nothing.
    /// </summary>
    public Func<FurnitureSpot, IReadOnlyList<PartPose>?>? Poses { get; init; }

    /// <summary>
    /// <see cref="Poses"/> answers one pose per model standing at the spot, in <see cref="ModelsAt"/>' order, rather than
    /// one per model of <see cref="Models"/>: for a kit of many models with one or two at each spot.
    /// </summary>
    public bool PosesByUse { get; init; }

    /// <summary>
    /// At most this many objects made a frame, and this many taken down (0: no limit): for a kit that swaps many
    /// pieces at once, so the swap never stalls a frame. Pieces going are hidden at once and taken down over the frames
    /// after.
    /// </summary>
    public int MostNewPerFrame { get; init; }

    public int MostGonePerFrame { get; init; }

    /// <summary>An extra condition, e.g. only in one venue's house. Asked every frame: keep it cheap.</summary>
    public Func<bool>? ShouldShow { get; init; }

    /// <summary>
    /// Which of the furnishings found get the prop (every one when null), e.g. only those on one floor. Asked once a
    /// second, on the framework thread, with every furnishing of the kind found in the house.
    /// </summary>
    public Func<List<FurnitureSpot>, List<FurnitureSpot>>? Choose { get; init; }

    /// <summary>
    /// Where the prop stands when it stands on no furnishing (a light on a truss): asked once a second in place of
    /// looking for <see cref="FurnitureIds"/>, which can then be empty. Leave <see cref="HideFurnishing"/> off with it.
    /// </summary>
    public Func<List<FurnitureSpot>>? Places { get; init; }

    /// <summary>
    /// Which of <see cref="Models"/> stand at a spot, by index (every one when null), so a kit of many pieces (a
    /// truss) makes only each spot's own objects. Asked once, when the spot is first found. <see cref="Poses"/> still
    /// answers by model index; the others' poses are never read.
    /// </summary>
    public Func<FurnitureSpot, IReadOnlyList<int>>? ModelsAt { get; init; }
}

/// <summary>A material of the prop and its three textures (by texture name), and its own glow (0: the prop's <see cref="PropSpec.Glow"/>).</summary>
public readonly record struct PropMaterial(string Name, string Diffuse, string Normal, string Specular, float Glow = 0f);

/// <summary>
/// Where one of a prop's models stands: its origin in the furnishing's frame (x along it, y up, z towards its front),
/// how it is turned in that frame (a turn about y by a positive angle goes anticlockwise seen from above), and whether
/// it shows at all. A model that isn't shown stays loaded, out of sight, ready to show again. <paramref name="Scale"/>
/// stretches it along its own axes (null: its own size), e.g. a level meter's bar sized every frame.
/// </summary>
public readonly record struct PartPose(Vector3 Local, Quaternion Turn, bool Shown = true, Vector3? Scale = null)
{
    public static readonly PartPose AtFurnishing = new(Vector3.Zero, Quaternion.Identity);

    public static readonly PartPose Hidden = new(Vector3.Zero, Quaternion.Identity, false);
}
