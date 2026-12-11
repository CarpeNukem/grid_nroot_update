using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using GameObjectStruct = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using RenderMaterial = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Material;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The venue's dance floor, driven by the show: a test so far (the owner, 2026-12-10: "also can we control dancefloor
/// characterscroll?"). The floor is a piece of the venue mod a mannequin wears, its tiles a characterscroll material
/// (mt_c0901a0001_wrs_dance_floor_tile_lights) whose colour table glows white on every other row. Like Penumbra's live
/// colour-table preview, this puts a copy of that table in place of the game's, with the lit rows' glow in the show's
/// colour at the beat's brightness, and puts the game's back when it stops. Only this deck's screen changes.
/// Found by its material's file name, never by an object's name, which is the client's language.
///
/// The tiles on the beat (the owner, 2026-12-11: "Yes, build it"): each tile reads its own column of the material's
/// light film (texture 3, sampler g_SamplerCatchlight, the venue's dance_floor_tile_lights_scroll.tex), so the deck puts
/// a picture one row high in the film's resource handle while a pattern plays (<see cref="FloorTiles"/>), and the
/// venue's film back when it stops. The deck holds a reference on the handle meanwhile, so it can always put the venue's
/// back, even after the floor's mannequin has gone.
/// </summary>
internal sealed unsafe class DanceFloor : IDisposable
{
    public const string MaterialName = "dance_floor_tile_lights";

    // A row is 8 columns of 4 halves (Dawntrail tables); its glow is halves 8 to 10.
    private const int RowHalves = 32, Glow = 8;
    private static readonly TimeSpan ScanEvery = TimeSpan.FromSeconds(2), UploadEvery = TimeSpan.FromMilliseconds(33);

    // The film: its file's name (the venue mod's, under Penumbra's redirect), and the hash of its sampler's name
    // (g_SamplerCatchlight) as the .mtrl stores it. The material's entries hold the shader package's own id for a
    // sampler, not that hash: found by name first, and failing that by the hash turned into the id.
    private const uint FilmSampler = 0xFEA0F3D2;
    private const string FilmName = "dance_floor_tile_lights_scroll";
    private const string TileMap = "stage/floor_tiles.json";

    private readonly Func<bool> atVenue;
    private readonly StageVisualiser visualiser;
    private readonly Func<bool> previewing;
    private readonly FloorSteps steps = new();
    private readonly Vector3[] picture = new Vector3[FloorTiles.FilmWidth];
    private readonly Half[] pictureHalves = new Half[FloorTiles.FilmWidth * 4];
    private FloorTiles? tiles;
    private string? tilesTrouble;

    // The Meter's rings, moved once a floor step (meterStep: the step they were moved for).
    private FloorMeter? meter;
    private long meterStep = long.MinValue;
    private int meterRings = 1;
    private TextureResourceHandle* film;
    private Texture* filmOriginal, filmInstalled;
    private int filmEntry = -1;
    private string filmFound = "the film isn't looked for until a pattern plays.";
    private (FloorPattern Pattern, long Step, FloorProbe Probe)? painted;
    private DateTime nextFilmTry, nextFilmUpload;
    private readonly Dictionary<int, float> overrides = new();
    private ushort objectIndex = ushort.MaxValue;
    private nint drawObject;
    private int tableSlot = -1, slot, material;
    private Texture* original, installed;
    private Half[] table = [], working = [];
    private int width, height;
    private DateTime nextScan, nextUpload;
    private string found = "not looked for yet";
    private Vector3 sentColour = new(-1f);
    private float sentBrightness = -1f;
    private bool overridesChanged;

    // The material's shader flags as the game loaded them, while a test has changed them. 0x10 is Penumbra's "Enable
    // Transparency": the tiles draw see-through, after the effects, and so over the fog and the mirror ball's spots.
    private uint? gameFlags;

    public DanceFloor(Func<bool> atVenue, StageVisualiser visualiser, Func<bool> previewing)
    {
        this.atVenue = atVenue;
        this.visualiser = visualiser;
        this.previewing = previewing;
    }

    /// <summary>Whether the floor's glow follows the show's colour while the stage's lights are up (the debug test).</summary>
    public bool Driving { get; set; }

    /// <summary>What the tiles do while the stage's lights are up: the venue's own film, or one of the deck's patterns.</summary>
    public FloorPattern Pattern { get; set; } = FloorPattern.Venue;

    /// <summary>A test picture held on the floor, lights up or not (/grid debug stage-floor tiles probe|rings|off).</summary>
    public FloorProbe Probe { get; private set; }

    /// <summary>Why the tiles aren't playing the pattern, for the STAGE window; null while they are (or nothing asks them to).</summary>
    public string? TilesTrouble { get; private set; }

    /// <summary>The floor's tiles, where each stands (loaded on first asking); null when the deck's map didn't load.</summary>
    public FloorTiles? Map
    {
        get
        {
            if (tiles is null && tilesTrouble is null)
                LoadTiles();
            return tiles;
        }
    }

    /// <summary>Whether the floor shows this deck's picture now (a pattern or a test), not the venue's own film.</summary>
    public bool Showing => painted is not null && filmInstalled != null;

    /// <summary>The picture on the floor while <see cref="Showing"/>: a tile's light in its column (square-rooted, as the film takes it).</summary>
    public IReadOnlyList<Vector3> Picture => picture;

    /// <summary>/grid debug stage-floor [on|off|set &lt;half 0-31&gt; &lt;value&gt;|cb &lt;index&gt; &lt;value&gt;|flags [hex]|reset].</summary>
    public string Command(string args)
    {
        var words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words.FirstOrDefault()?.ToLowerInvariant())
        {
            case "on":
                Driving = true;
                return "the dance floor follows the show while the lights are up. " + Report();
            case "off":
                Driving = false;
                Probe = FloorProbe.None;
                Restore();
                RestoreFilm();
                RestoreFlags();
                return "the dance floor is the venue's own again (a pattern picked in STAGE still plays while the lights are up).";
            case "tiles" when words.Length == 2:
                switch (words[1].ToLowerInvariant())
                {
                    case "probe":
                        Probe = FloorProbe.Strips;
                        return "the main floor in front of the stage should turn red and the rest blue, lights up or not ('tiles off' ends it). " + FilmReport();
                    case "rings":
                        Probe = FloorProbe.Rings;
                        return "rings out from the stage in the rainbow's colours, red touching the stage ('tiles off' ends it). " + FilmReport();
                    case "off":
                        Probe = FloorProbe.None;
                        return "the test picture is off.";
                }
                return "tiles probe|rings|off.";
            case "flags" when words.Length == 2 &&
                              uint.TryParse(words[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? words[1][2..] : words[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags):
                return SetFlags(flags);
            case "flags":
                return SetFlags(null);
            case "set" when words.Length == 3 && int.TryParse(words[1], out var half) && half is >= 0 and < RowHalves &&
                            float.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var value):
                overrides[half] = value;
                overridesChanged = true;
                Driving = true;
                return $"half {half} of the lit rows set to {value} (they follow the show too; 'reset' undoes it).";
            case "cb" when words.Length == 3 && int.TryParse(words[1], out var index) &&
                           float.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var number):
                return SetConstant(index, number);
            case "reset":
                overrides.Clear();
                overridesChanged = true;
                RestoreFlags();
                return "the test values are cleared.";
            default:
                return Report();
        }
    }

    /// <summary>Once a frame, on the framework thread: the moment while the lights are up, null otherwise.</summary>
    public void Update(StageMoment? moment)
    {
        var here = atVenue();
        var tilesWanted = here && (Probe != FloorProbe.None || (moment is not null && Pattern != FloorPattern.Venue));
        // The glow follows the show only under the venue's own film: a pattern's picture carries its own colours.
        var tableWanted = here && Driving && moment is not null && !tilesWanted;
        if (!tilesWanted)
        {
            // Away from the venue the deck lets go of the film's handle too, so the game can unload it.
            if (!here && film != null)
                ForgetFilm("left the venue.");
            RestoreFilm();
            TilesTrouble = null;
        }
        if (!tableWanted)
            Restore();
        if (!tilesWanted && !tableWanted)
            return;

        var frame = PluginService.Framework.LastUpdateUTC;
        if (!Holding() && frame >= nextScan)
        {
            nextScan = frame + ScanEvery;
            Find();
        }

        if (!Holding())
        {
            if (tilesWanted)
                TilesTrouble = "The dance floor isn't in sight yet.";
            return;
        }

        if (tilesWanted)
        {
            DriveTiles(moment, frame);
            return;
        }

        if (moment is not { } now || tableSlot < 0 || frame < nextUpload)
            return;

        var colour = now.Colour;
        var brightness = now.Brightness;
        if (!overridesChanged && Vector3.DistanceSquared(colour, sentColour) < 1e-5f && MathF.Abs(brightness - sentBrightness) < 0.004f)
            return;

        nextUpload = frame + UploadEvery;
        if (Upload(colour * brightness))
        {
            sentColour = colour;
            sentBrightness = brightness;
            overridesChanged = false;
        }
    }

    public void Dispose()
    {
        Restore();
        ForgetFilm("the deck closed.");
        RestoreFlags();
    }

    /// <summary>The pattern's picture each step (or the test picture), into the film.</summary>
    private void DriveTiles(StageMoment? moment, DateTime frame)
    {
        if (tiles is null && tilesTrouble is null)
            LoadTiles();
        if (tiles is null)
        {
            TilesTrouble = "The deck's map of the floor's tiles didn't load: " + tilesTrouble;
            return;
        }

        if (film == null || !FilmStillHeld())
        {
            if (frame < nextFilmTry)
                return;
            nextFilmTry = frame + ScanEvery;
            AdoptFilm();
            if (film == null)
            {
                TilesTrouble = "The floor's light film can't be swapped: " + filmFound;
                return;
            }
        }

        // The beat counts on whatever paints, so a pattern picked between steps waits for nothing. A change shown with
        // no music steps on every beat of the resting tempo, as if music played.
        var preview = !visualiser.Hearing && previewing();
        if (moment is { } now)
        {
            var clock = visualiser.Clock;
            steps.Advance(now.Beats, clock.Running ? clock.Bpm / (visualiser.HalfTime ? 2f : 1f) : 0f, visualiser.Hearing || preview, (frame - DateTime.UnixEpoch).TotalSeconds);
        }

        // The meter hears every frame and moves a ring once a step, whether or not this frame paints.
        if (meter is not null)
        {
            if (visualiser.Hearing)
                meter.Hear(visualiser.LevelDb);
            if (steps.Step != meterStep)
            {
                meterStep = steps.Step;
                meterRings = meter.Step(full: preview);
            }
        }

        var want = (Pattern, steps.Step, Probe);
        if (painted == want && filmInstalled != null)
        {
            TilesTrouble = null;
            return;
        }
        if (frame < nextFilmUpload)
            return;
        nextFilmUpload = frame + UploadEvery;

        if (Probe != FloorProbe.None)
            tiles.Probe(Probe, picture);
        else
            tiles.Paint(Pattern, steps.Step, meterRings, visualiser.Scheme.For(ColourGroup.Floor) ?? visualiser.Scheme.ShowColours, picture);

        if (UploadFilm())
        {
            // Said once each time the floor starts on a pattern, so the log tells what the floor showed when.
            if (painted is null || painted.Value.Pattern != want.Pattern || painted.Value.Probe != want.Probe)
                PluginService.Log.Information($"[stage floor] the floor plays {(Probe != FloorProbe.None ? $"the {Probe} test" : FloorTiles.Name(Pattern))}.");
            painted = want;
            TilesTrouble = null;
        }
        else
        {
            TilesTrouble = "The floor's light film can't be swapped: " + filmFound;
        }
    }

    private void LoadTiles()
    {
        try
        {
            using var stream = typeof(DanceFloor).Assembly.GetManifestResourceStream(TileMap)
                               ?? throw new InvalidOperationException($"{TileMap} isn't in the deck.");
            using var reader = new System.IO.StreamReader(stream);
            tiles = FloorTiles.Parse(reader.ReadToEnd());
            meter = new FloorMeter(tiles.Rings);
            PluginService.Log.Information($"[stage floor] {tiles.Tiles.Length} tiles in the map.");
        }
        catch (Exception exception)
        {
            tilesTrouble = exception.Message;
            PluginService.Log.Warning(exception, "[stage floor] The tile map didn't load.");
        }
    }

    /// <summary>Finds the film in the held floor's material, and holds its handle and the venue's picture.</summary>
    private void AdoptFilm()
    {
        ForgetFilm("looking for the film.");
        var mat = HeldMaterial();
        if (mat == null)
        {
            filmFound = "no floor material held.";
            return;
        }

        var entry = -1;
        var how = "by its name";
        var seen = new StringBuilder();
        for (var i = 0; i < mat->TextureCount; i++)
        {
            var each = mat->Textures[i].Texture;
            var eachName = each == null ? "(none)" : each->FileName.ToString();
            seen.Append($" [{i}] id 0x{mat->Textures[i].Id:X8} {eachName};");
            if (entry < 0 && each != null && eachName.Contains(FilmName, StringComparison.OrdinalIgnoreCase))
                entry = i;
        }

        var samplerId = SamplerId(mat, FilmSampler);
        if (entry < 0 && samplerId is { } id)
        {
            for (var i = 0; i < mat->TextureCount; i++)
            {
                if (mat->Textures[i].Id == id && mat->Textures[i].Texture != null)
                {
                    entry = i;
                    how = $"by its sampler (id 0x{id:X8})";
                    break;
                }
            }
        }

        if (entry < 0)
        {
            filmFound = $"none of the floor material's {mat->TextureCount} textures is the film (no {FilmName}, and sampler 0x{FilmSampler:X8} " +
                        (samplerId is { } missed ? $"is id 0x{missed:X8}, on none of them)." : "isn't in its shader package).") + " Its textures:" + seen;
            PluginService.Log.Warning($"[stage floor] {filmFound}");
            return;
        }

        var handle = mat->Textures[entry].Texture;
        var texture = handle->Texture;
        if (texture == null)
        {
            filmFound = "the film hasn't loaded yet.";
            return;
        }

        var name = handle->FileName.ToString();
        film = handle;
        film->IncRef();
        filmOriginal = texture;
        filmOriginal->IncRef();
        filmInstalled = null;
        filmEntry = entry;
        painted = null;
        filmFound = $"texture {entry}, found {how}: {name}, {texture->ActualWidth}x{texture->ActualHeight}.";
        PluginService.Log.Information($"[stage floor] film: {filmFound} The material's textures:{seen}");
    }

    /// <summary>The shader package's own id for the sampler whose name hashes to <paramref name="crc"/>, or null.</summary>
    private static uint? SamplerId(RenderMaterial* mat, uint crc)
    {
        var handle = mat->MaterialResourceHandle;
        var package = handle == null || handle->ShaderPackageResourceHandle == null ? null : handle->ShaderPackageResourceHandle->ShaderPackage;
        if (package == null)
            return null;
        foreach (var sampler in package->SamplersSpan)
        {
            if (sampler.CRC == crc)
                return sampler.Id;
        }
        return null;
    }

    /// <summary>Whether the floor's material still uses the film handle held, with the venue's picture or the deck's in it.</summary>
    private bool FilmStillHeld()
    {
        var mat = HeldMaterial();
        if (mat == null || filmEntry >= mat->TextureCount || mat->Textures[filmEntry].Texture != film)
        {
            ForgetFilm("the floor's material changed its film.");
            return false;
        }
        var current = film->Texture;
        if (current != filmInstalled && current != filmOriginal)
        {
            ForgetFilm("the game put another picture in the film.");
            return false;
        }
        return true;
    }

    private bool UploadFilm()
    {
        for (var c = 0; c < FloorTiles.FilmWidth; c++)
        {
            pictureHalves[c * 4] = (Half)picture[c].X;
            pictureHalves[c * 4 + 1] = (Half)picture[c].Y;
            pictureHalves[c * 4 + 2] = (Half)picture[c].Z;
            pictureHalves[c * 4 + 3] = (Half)1f;
        }

        var fresh = Texture.CreateTexture2D(FloorTiles.FilmWidth, 1, 1, TextureFormat.R16G16B16A16_FLOAT,
            TextureFlags.TextureNoSwizzle | TextureFlags.Immutable | TextureFlags.Managed, 7);
        if (fresh == null)
        {
            filmFound = "the game made no texture for the picture.";
            return false;
        }
        bool filled;
        fixed (Half* contents = pictureHalves)
            filled = fresh->InitializeContents(contents);
        if (!filled)
        {
            fresh->DecRef();
            filmFound = "the picture's texture didn't fill.";
            return false;
        }

        var current = film->Texture;
        film->Texture = fresh;
        // The handle's reference goes with the picture it held; the deck keeps its own on the venue's.
        current->DecRef();
        filmInstalled = fresh;
        return true;
    }

    /// <summary>Puts the venue's film back in its handle (held by the deck, so it's there even if the floor has gone).</summary>
    private void RestoreFilm()
    {
        if (filmInstalled == null || film == null)
            return;
        if (film->Texture == filmInstalled)
        {
            film->Texture = filmOriginal;
            filmOriginal->IncRef();
            filmInstalled->DecRef();
        }
        filmInstalled = null;
        painted = null;
    }

    private void ForgetFilm(string why)
    {
        RestoreFilm();
        if (filmOriginal != null)
            filmOriginal->DecRef();
        if (film != null)
            film->DecRef();
        film = null;
        filmOriginal = filmInstalled = null;
        filmEntry = -1;
        painted = null;
        filmFound = why;
    }

    private string FilmReport()
    {
        if (!Holding())
            Find();
        if (Holding() && film == null)
            AdoptFilm();
        var report = "Film: " + filmFound;
        PluginService.Log.Information($"[stage floor] {report}");
        return report;
    }

    /// <summary>What it found, and what the material holds: its colour table's lit rows and its constants.</summary>
    public string Report()
    {
        if (!Holding())
            Find();
        var text = new StringBuilder(found);
        if (Holding())
        {
            var lit = Enumerable.Range(0, height).Count(row => IsLit(row));
            text.Append($" Colour table {width}x{height}, {lit} glowing rows; ");
            text.Append(installed != null ? "the deck's copy is in." : "the game's own is in.");
            text.Append(" Film: ").Append(filmFound).Append(filmInstalled != null ? " The deck's picture is in." : "");
            var constants = Constants();
            if (constants.Length > 0)
                text.Append(" Constants: ").Append(string.Join(", ", constants.ToArray().Select((v, i) => $"{i}={v:0.####}")));
        }

        var report = text.ToString();
        PluginService.Log.Information($"[stage floor] {report}");
        return report;
    }

    private bool Holding()
    {
        if (objectIndex == ushort.MaxValue)
            return false;
        // Still there, with the same model: anything else and the pointers are someone else's now.
        var obj = PluginService.Objects[objectIndex];
        if (obj is not null && ((GameObjectStruct*)obj.Address)->DrawObject == (DrawObject*)drawObject)
            return true;
        Forget("the floor's mannequin went away.");
        return false;
    }

    private void Find()
    {
        foreach (var obj in PluginService.Objects)
        {
            if (obj is null)
                continue;
            var draw = ((GameObjectStruct*)obj.Address)->DrawObject;
            if (draw == null || draw->Object.GetObjectType() != ObjectType.CharacterBase)
                continue;

            var body = (CharacterBase*)draw;
            for (var s = 0; s < body->SlotCount; s++)
            {
                var model = body->Models[s];
                if (model == null)
                    continue;
                for (var m = 0; m < model->MaterialCount && m < CharacterBase.MaterialsPerSlot; m++)
                {
                    var mat = model->Materials[m];
                    if (mat == null || mat->MaterialResourceHandle == null)
                        continue;
                    var name = mat->MaterialResourceHandle->FileName.ToString();
                    if (!name.Contains(MaterialName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    Adopt(obj.ObjectIndex, body, s, m, name);
                    return;
                }
            }
        }

        found = "no dance floor in sight (it's the venue mod's, on a mannequin at the venue).";
    }

    private void Adopt(ushort index, CharacterBase* body, int s, int m, string name)
    {
        var handle = body->Models[s]->Materials[m]->MaterialResourceHandle;
        var at = s * CharacterBase.MaterialsPerSlot + m;
        var texture = body->ColorTableTextures[at];

        // Held whatever its colour table: the tiles' patterns only need its film.
        objectIndex = index;
        drawObject = (nint)body;
        slot = s;
        material = m;
        tableSlot = -1;
        table = working = [];
        width = height = 0;
        original = installed = null;
        sentBrightness = -1f;
        found = $"found {name} on object {index}, model {s}, material {m}.";

        if (!handle->HasColorTable || texture == null)
            found += " It has no colour table for the glow test.";
        else if (handle->ColorTableWidth * 4 != RowHalves || texture->ActualWidth != handle->ColorTableWidth || texture->ActualHeight != handle->ColorTableHeight)
            found += $" Its colour table is {handle->ColorTableWidth}x{handle->ColorTableHeight} (texture {texture->ActualWidth}x{texture->ActualHeight}), not the 8-wide table the glow test knows.";
        else
        {
            width = handle->ColorTableWidth;
            height = handle->ColorTableHeight;
            tableSlot = at;
            table = handle->ColorTableSpan.ToArray();
            working = new Half[table.Length];
            original = texture;
            original->IncRef();
        }
        PluginService.Log.Information($"[stage floor] {found}");
    }

    private bool IsLit(int row)
    {
        var at = row * RowHalves + Glow;
        return (float)table[at] > 0.01f || (float)table[at + 1] > 0.01f || (float)table[at + 2] > 0.01f;
    }

    private bool Upload(Vector3 glow)
    {
        var body = (CharacterBase*)drawObject;
        var current = body->ColorTableTextures[tableSlot];
        if (current != installed && current != original)
        {
            // The game made the table again (a redraw, a dye): start over from its new one.
            Forget("the game remade the floor's colour table.");
            return false;
        }

        Array.Copy(table, working, table.Length);
        for (var row = 0; row < height; row++)
        {
            if (!IsLit(row))
                continue;
            var at = row * RowHalves;
            working[at + Glow] = (Half)((float)table[at + Glow] * glow.X);
            working[at + Glow + 1] = (Half)((float)table[at + Glow + 1] * glow.Y);
            working[at + Glow + 2] = (Half)((float)table[at + Glow + 2] * glow.Z);
        }

        foreach (var (half, value) in overrides)
        {
            // Every row where the game's table has something there; if no row does, every row.
            var anyRow = Enumerable.Range(0, height).Any(row => MathF.Abs((float)table[row * RowHalves + half]) > 1e-6f);
            for (var row = 0; row < height; row++)
            {
                if (!anyRow || MathF.Abs((float)table[row * RowHalves + half]) > 1e-6f)
                    working[row * RowHalves + half] = (Half)value;
            }
        }

        var fresh = Texture.CreateTexture2D(width, height, 1, TextureFormat.R16G16B16A16_FLOAT,
            TextureFlags.TextureNoSwizzle | TextureFlags.Immutable | TextureFlags.Managed, 7);
        if (fresh == null)
            return false;
        bool filled;
        fixed (Half* contents = working)
            filled = fresh->InitializeContents(contents);
        if (!filled)
        {
            fresh->DecRef();
            return false;
        }

        body->ColorTableTextures[tableSlot] = fresh;
        // The table's own reference goes with the texture it held; the deck keeps its own on the game's original.
        current->DecRef();
        installed = fresh;
        return true;
    }

    private Span<float> Constants()
    {
        if (!Holding())
            return default;
        var model = ((CharacterBase*)drawObject)->Models[slot];
        if (model == null || material >= model->MaterialCount)
            return default;
        var mat = model->Materials[material];
        return mat == null || mat->MaterialParameterCBuffer == null ? default : mat->MaterialParameterCBuffer->TryGetBuffer();
    }

    private string SetConstant(int index, float value)
    {
        if (!Holding())
            Find();
        var constants = Constants();
        if (constants.IsEmpty)
            return "no constants to change: " + found;
        if (index < 0 || index >= constants.Length)
            return $"the material has constants 0 to {constants.Length - 1}.";
        var was = constants[index];
        constants[index] = value;
        return $"constant {index}: {was:0.####} -> {value:0.####} (stays until the floor is redrawn).";
    }

    private RenderMaterial* HeldMaterial()
    {
        if (!Holding())
            return null;
        var model = ((CharacterBase*)drawObject)->Models[slot];
        return model == null || material >= model->MaterialCount ? null : model->Materials[material];
    }

    /// <summary>The tiles' shader flags, or (a test) set to <paramref name="flags"/>; the game's come back with off or reset.</summary>
    private string SetFlags(uint? flags)
    {
        if (!Holding())
            Find();
        var mat = HeldMaterial();
        if (mat == null)
            return "no material to look at: " + found;
        var was = mat->ShaderFlags;
        if (flags is not { } wanted)
        {
            var report = $"the tiles' shader flags are 0x{was:X}" + (gameFlags is { } game ? $" (the game's are 0x{game:X})." : ".");
            PluginService.Log.Information($"[stage floor] {report}");
            return report;
        }

        gameFlags ??= was;
        mat->ShaderFlags = wanted;
        var said = $"the tiles' shader flags 0x{was:X} -> 0x{wanted:X} (the game's 0x{gameFlags:X} come back with 'off' or 'reset').";
        PluginService.Log.Information($"[stage floor] {said}");
        return said;
    }

    private void RestoreFlags()
    {
        if (gameFlags is not { } game)
            return;
        var mat = HeldMaterial();
        if (mat != null)
            mat->ShaderFlags = game;
        gameFlags = null;
    }

    /// <summary>Puts the game's own table back, while its mannequin is still there.</summary>
    private void Restore()
    {
        if (installed == null || !Holding())
            return;
        var body = (CharacterBase*)drawObject;
        if (body->ColorTableTextures[tableSlot] == installed)
        {
            // The table takes the deck's reference on the original back; the deck's copy goes.
            body->ColorTableTextures[tableSlot] = original;
            installed->DecRef();
            original->IncRef();
        }

        installed = null;
        sentBrightness = -1f;
    }

    private void Forget(string why)
    {
        ForgetFilm(why);
        if (original != null)
            original->DecRef();
        original = installed = null;
        gameFlags = null;
        objectIndex = ushort.MaxValue;
        drawObject = 0;
        tableSlot = -1;
        found = why;
    }
}
