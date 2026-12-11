using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using SceneObject = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Object;

namespace GridNrootUpdate.WorldProps;

/// <summary>
/// What kind of scene object something is, found without calling into it. Asking the object itself (its
/// GetObjectType) crashes the game when the object is half torn down: its function table is then the abstract base
/// one, whose entry is a "pure virtual call" stub. Every real GetObjectType is a tiny "return N" (mov eax, N; ret), so
/// the number is read straight out of those bytes, and anything else, or anything pointing outside the game's own
/// code, is treated as unknown and skipped.
/// </summary>
public static unsafe class SceneTypes
{
    private const int GetObjectTypeSlot = 2;

    private static readonly Dictionary<nint, ObjectType?> Known = new();
    private static readonly (nint Start, nint End) Game = GameRange();

    public static ObjectType? Of(SceneObject* obj)
    {
        if (obj == null)
            return null;
        var table = *(nint*)obj;
        if (!Known.TryGetValue(table, out var type))
        {
            type = Read(table, out var ask);
            // Not the usual shape, but not the crash stub either: asking this object is safe.
            if (ask)
                return obj->GetObjectType();
            Known[table] = type;
        }
        return type;
    }

    public static bool Is(SceneObject* obj, ObjectType type) => Of(obj) == type;

    private static ObjectType? Read(nint table, out bool ask)
    {
        ask = false;
        if (!InGame(table))
            return null;
        var code = ((nint*)table)[GetObjectTypeSlot];
        if (!InGame(code))
            return null;
        var bytes = (byte*)code;
        if (bytes[0] == 0xB8 && bytes[5] == 0xC3)
            return (ObjectType)(*(int*)(bytes + 1));
        if (bytes[0] == 0x33 && bytes[1] == 0xC0 && bytes[2] == 0xC3)
            return (ObjectType)0;
        // The pure-virtual-call stub (a torn-down object) starts "sub rsp, 28h; call ...".
        ask = !(bytes[0] == 0x48 && bytes[1] == 0x83 && bytes[2] == 0xEC && bytes[4] == 0xE8);
        return null;
    }

    private static bool InGame(nint address) => address >= Game.Start && address + 16 <= Game.End;

    private static (nint, nint) GameRange()
    {
        using var process = Process.GetCurrentProcess();
        var module = process.MainModule!;
        return (module.BaseAddress, module.BaseAddress + module.ModuleMemorySize);
    }
}
