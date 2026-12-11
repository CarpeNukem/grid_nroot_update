using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GridNrootUpdate.WorldProps;

/// <summary>
/// Edits a .mtrl file's bytes: swap its texture paths, draw both sides, set a shader constant. Starting from a
/// vanilla material keeps the shader keys and constants the game expects; only what's changed here differs.
/// </summary>
public static class MaterialPatch
{
    /// <summary>A copy of a material with its texture paths replaced (any length): the string table is rebuilt.</summary>
    public static byte[] WithTextures(byte[] material, string[] textures)
    {
        int stringSize = BitConverter.ToUInt16(material, 8), shaderOffset = BitConverter.ToUInt16(material, 10);
        int texCount = material[12], uvCount = material[13], colourCount = material[14];
        if (textures.Length != texCount)
            throw new InvalidOperationException($"The material has {texCount} textures, not {textures.Length}.");
        var stringsStart = 16 + 4 * (texCount + uvCount + colourCount);
        string Old(int offset)
        {
            var at = stringsStart + offset;
            var end = Array.IndexOf(material, (byte)0, at);
            return Encoding.ASCII.GetString(material, at, end - at);
        }

        var table = new MemoryStream();
        var head = material.AsSpan(0, stringsStart).ToArray();
        ushort Add(string text)
        {
            var offset = (ushort)table.Length;
            table.Write(Encoding.ASCII.GetBytes(text));
            table.WriteByte(0);
            return offset;
        }

        for (var i = 0; i < texCount; i++)
            BitConverter.GetBytes(Add(textures[i])).CopyTo(head, 16 + 4 * i);
        for (var i = 0; i < uvCount + colourCount; i++)
        {
            var entry = 16 + 4 * (texCount + i);
            BitConverter.GetBytes(Add(Old(BitConverter.ToUInt16(material, entry)))).CopyTo(head, entry);
        }
        BitConverter.GetBytes(Add(Old(shaderOffset))).CopyTo(head, 10);
        while (table.Length % 4 != 0)
            table.WriteByte(0);
        BitConverter.GetBytes((ushort)table.Length).CopyTo(head, 8);

        var output = new MemoryStream();
        output.Write(head);
        output.Write(table.ToArray());
        output.Write(material.AsSpan(stringsStart + stringSize));
        var result = output.ToArray();
        BitConverter.GetBytes((ushort)result.Length).CopyTo(result, 4);
        return result;
    }

    /// <summary>Draw both sides (clears the "hide back faces" flag).</summary>
    public static void BothSides(byte[] material)
    {
        var header = MaterialHeader(material);
        var flags = BitConverter.ToUInt16(material, header + 8);
        BitConverter.GetBytes((ushort)(flags & ~0x0001)).CopyTo(material, header + 8);
    }

    /// <summary>Writes a shader constant's values (only if the material has that constant).</summary>
    public static bool SetConstant(byte[] material, uint id, params float[] values)
    {
        var header = MaterialHeader(material);
        int keys = BitConverter.ToUInt16(material, header + 2), constants = BitConverter.ToUInt16(material, header + 4);
        int samplers = BitConverter.ToUInt16(material, header + 6);
        var table = header + 12 + 8 * keys;
        var valuesStart = table + 8 * constants + 12 * samplers;
        for (var i = 0; i < constants; i++)
        {
            var at = table + 8 * i;
            if (BitConverter.ToUInt32(material, at) != id)
                continue;
            var offset = BitConverter.ToUInt16(material, at + 4);
            var size = BitConverter.ToUInt16(material, at + 6);
            for (var v = 0; v < values.Length && v * 4 < size; v++)
                BitConverter.GetBytes(values[v]).CopyTo(material, valuesStart + offset + v * 4);
            return true;
        }
        return false;
    }

    /// <summary>Where the material's own header starts: after the file header, the paths, extra data and the colour table.</summary>
    private static int MaterialHeader(byte[] material)
    {
        var dataSet = BitConverter.ToUInt16(material, 6);
        var strings = BitConverter.ToUInt16(material, 8);
        int textures = material[12], uvSets = material[13], colourSets = material[14], additional = material[15];
        return 16 + 4 * (textures + uvSets + colourSets) + strings + additional + dataSet;
    }
}
