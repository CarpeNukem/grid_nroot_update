// PropBuilder: builds the files a Dalamud plugin needs to stand a custom model in the world.
//
//   PropBuilder cardtable <outDir> <logo>   the Grid's card table for the Everkeep Dining Table (into WorldProps/Assets)
//   PropBuilder pooltable <outDir> <logo>   the Grid's pool table, balls and cues for the Billiard Table (into WorldProps/Assets/Pool)
//   PropBuilder movinghead <outDir>         the DJ truss's moving-head light: base, yoke, head and its lenses (into WorldProps/Assets/Stage)
//   PropBuilder truss <outDir>              the DJ truss, its LED strips, speakers and laser bodies, with placements.json and
//                                           hang_points.json (into WorldProps/Assets/Stage; the VFX project's design)
//   PropBuilder edgebars <outDir>           the stage edge's spectrum bars and their peak caps (into WorldProps/Assets/Stage)
//   PropBuilder liftdoors <outDir>          the club's moving lift doors (into WorldProps/Assets/Lift)
//   PropBuilder scanner <outDir>            the entrance's laser scanner, its wall unit (into WorldProps/Assets/Scanner)
//   PropBuilder example <outDir>            the skill's demo prop: a table for the Sharlayan Desk and its spinning wheel
//   PropBuilder furniture <row or item>     a furnishing's model key and the model and collision files that draw it
//   PropBuilder obj <model> <out.obj>       a game model as an OBJ, to look at or measure
//   PropBuilder info <path> [<path> ...]    what a .mdl or .mtrl holds (a game path, or a file on disk)
//   PropBuilder extract <gamePath> <file>   copies a file out of the game
//
// Set FFXIV_SQPACK to the game's sqpack folder first (...\FINAL FANTASY XIV - A Realm Reborn\game\sqpack, or the
// Steam one): the model template is read from it.
//
// To make your own prop, copy ExampleTable.cs, change the shapes and the paint, and add a command for it below.

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 0)
            return Usage();
        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "example" when args.Length == 2:
                    ExampleTable.Build(args[1]);
                    return 0;
                case "cardtable" when args.Length == 3:
                    CardTable.Build(args[1], args[2]);
                    return 0;
                case "pooltable" when args.Length == 3:
                    PoolTableModel.Build(args[1], args[2]);
                    return 0;
                case "movinghead" when args.Length == 2:
                    MovingHeadModel.Build(args[1]);
                    return 0;
                case "truss" when args.Length == 2:
                    TrussModel.Build(args[1]);
                    return 0;
                case "edgebars" when args.Length == 2:
                    EdgeBarModel.Build(args[1]);
                    return 0;
                case "liftdoors" when args.Length == 2:
                    LiftDoorModel.Build(args[1]);
                    return 0;
                case "scanner" when args.Length == 2:
                    ScannerModel.Build(args[1]);
                    return 0;
                case "info" when args.Length >= 2:
                    foreach (var path in args.Skip(1))
                        Info.Print(path);
                    return 0;
                case "extract" when args.Length == 3:
                    File.WriteAllBytes(args[2], GameFiles.Read(args[1]));
                    Console.WriteLine($"wrote {args[2]}");
                    return 0;
                case "screens" when args.Length == 3:
                    ScreenModel.Build(args[1], args[2]);
                    return 0;
                case "mirrorball" when args.Length == 2:
                    MirrorBallModel.Build(args[1]);
                    return 0;
                case "ledkit" when args.Length == 2:
                    LedKitModel.Build(args[1]);
                    return 0;
                case "png" when args.Length >= 3:
                    TexToPng.Convert(args[1], args.Skip(2));
                    return 0;
                case "furniture" when args.Length == 2:
                    Furniture.Describe(args[1]);
                    return 0;
                case "obj" when args.Length == 3:
                    Furniture.Obj(args[1], args[2]);
                    return 0;
                default:
                    return Usage();
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(Environment.GetEnvironmentVariable("PROPBUILDER_TRACE") is null ? ex.Message : ex.ToString());
            return 1;
        }
    }

    static int Usage()
    {
        Console.Error.WriteLine("PropBuilder cardtable <outDir> <logo.png> | pooltable <outDir> <logo.png> | movinghead <outDir> | truss <outDir> | edgebars <outDir> | liftdoors <outDir> | scanner <outDir> | example <outDir> | info <path>... | extract <gamePath> <file> | furniture <row or item> | obj <model> <out.obj>   (set FFXIV_SQPACK first)");
        return 2;
    }
}
