using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using RedFury.Meta;
using RedFury.Resources;

namespace HikariHopper.Tests;

// Independent schema emitter: intentionally relocates fields away from retail offsets.
internal sealed class Rdr2WorldFixture
{
    internal sealed class Schema(uint hash)
    {
        internal uint Hash = hash;
        internal List<(uint Hash, MetaDataType Type, int Offset)> Fields = [];
        internal int Size = 16;
        internal Dictionary<uint, uint> TypeNames = [];
        internal Dictionary<uint, ushort> ReferenceIndices = [];
        internal Schema Fixed(uint hash, int length)
        { Fields.Add((hash, MetaDataType.Bytes, Size)); TypeNames[hash] = (uint)length; Size += length; return this; }
        internal Schema Embedded(uint hash, Schema schema)
        { Fields.Add((hash, MetaDataType.Structure, Size)); TypeNames[hash] = schema.Hash; Size += schema.Size; return this; }
        internal Schema Add(MetaDataType type, params uint[] hashes)
        {
            foreach (uint field in hashes)
            {
                Fields.Add((field, type, Size));
                Size += type switch { MetaDataType.Matrix34 => 48, MetaDataType.Vector3 => 12, MetaDataType.BlockPointer or MetaDataType.UInt64 or MetaDataType.Guid => 8, MetaDataType.Array or MetaDataType.String or MetaDataType.AlignedVector3 or MetaDataType.Vector4 => 16, _ => 4 };
            }
            return this;
        }
        internal int Offset(uint hash) => Fields.Single(f => f.Hash == hash).Offset;
    }
    internal sealed class Object(Schema schema, int block)
    {
        internal Schema Schema = schema;
        internal int Block = block;
        internal byte[] Bytes = new byte[schema.Size];
        internal void U(uint hash, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Bytes.AsSpan(Schema.Offset(hash)), value);
        internal void Q(uint hash, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Bytes.AsSpan(Schema.Offset(hash)), value);
        internal void F(uint hash, float value) => U(hash, BitConverter.SingleToUInt32Bits(value));
        internal void Raw(uint hash, ReadOnlySpan<byte> bytes) => bytes.CopyTo(Bytes.AsSpan(Schema.Offset(hash)));
        internal void Inline(uint hash, Object value) => Raw(hash, value.Bytes);
        internal void V(uint hash, Vector4 value)
        {
            int o = Schema.Offset(hash);
            foreach (float f in new[] { value.X, value.Y, value.Z, value.W }) { BinaryPrimitives.WriteSingleLittleEndian(Bytes.AsSpan(o), f); o += 4; }
        }
        internal void Array(uint hash, int block, int count, int offset = 0)
        {
            int o = Schema.Offset(hash); BinaryPrimitives.WriteUInt64LittleEndian(Bytes.AsSpan(o), (uint)block | (ulong)(uint)offset << 20);
            BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(o + 8), checked((ushort)count));
            BinaryPrimitives.WriteUInt16LittleEndian(Bytes.AsSpan(o + 10), checked((ushort)count));
        }
    }
    private readonly List<Schema> schemas = [];
    private readonly List<(uint Type, byte[] Bytes)> blocks = [];
    internal int Block(uint type, byte[] bytes) { blocks.Add((type, bytes)); return blocks.Count; }
    internal Object Add(Schema schema)
    {
        if (!schemas.Contains(schema)) schemas.Add(schema);
        var value = new Object(schema, blocks.Count + 1); Block(schema.Hash, value.Bytes); return value;
    }
    internal void Pointers(Object owner, uint field, params Object[] targets)
    {
        byte[] bytes = new byte[targets.Length * 8];
        for (int i = 0; i < targets.Length; i++) BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(i * 8), (uint)targets[i].Block);
        owner.Array(field, Block((uint)MetaDataType.StructurePointer, bytes), targets.Length);
    }
    internal void UInts(Object owner, uint field, bool hashes, params uint[] values)
    {
        byte[] bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        owner.Array(field, Block((uint)(hashes ? MetaDataType.Hash : MetaDataType.UInt32), bytes), values.Length);
    }
    internal void String(Object owner, uint field, string value)
    { byte[] bytes = Encoding.UTF8.GetBytes(value); owner.Array(field, Block((uint)MetaDataType.Int8, bytes), bytes.Length); }
    internal Rsc8Resource Build(Object root)
    {
        int offset = 0x60 + schemas.Count * 32 + blocks.Count * 16 + schemas.Sum(s => s.Fields.Count * 16) + blocks.Sum(b => b.Bytes.Length);
        byte[] bytes = new byte[(offset + 15) & ~15];
        void U(int o, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(o), v);
        void H(int o, int v) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(o), checked((ushort)v));
        void P(int o, int v) => BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(o), 0x50000000UL + (uint)v);
        U(16, 0x50524430); H(20, 0x79); U(32, (uint)root.Block); P(40, 0x60); H(72, schemas.Count); H(76, blocks.Count);
        int table = 0x60 + schemas.Count * 32; P(56, table); offset = table + blocks.Count * 16;
        for (int i = 0; i < schemas.Count; i++)
        {
            var s = schemas[i]; int o = 0x60 + i * 32; U(o, s.Hash); P(o + 16, offset); U(o + 24, (uint)s.Size); H(o + 30, s.Fields.Count);
            foreach (var f in s.Fields) { U(offset, f.Hash); U(offset + 4, (uint)f.Offset); bytes[offset + 8] = (byte)f.Type; H(offset + 10, s.ReferenceIndices.GetValueOrDefault(f.Hash)); U(offset + 12, s.TypeNames.GetValueOrDefault(f.Hash)); offset += 16; }
        }
        for (int i = 0; i < blocks.Count; i++)
        {
            var b = blocks[i]; int o = table + i * 16; U(o, b.Type); U(o + 4, (uint)b.Bytes.Length); P(o + 8, offset); b.Bytes.CopyTo(bytes, offset); offset += b.Bytes.Length;
        }
        return new(new(0, 0, 255, 0, (uint)bytes.Length, 0), bytes);
    }
    internal static Schema MapSchema() => new Schema(0xD3593FA6)
        .Add(MetaDataType.Hash, 0xE6E17F14, 0xA99C4651).Add(MetaDataType.UInt32, 0x67D26872, 0x6A675035)
        .Add(MetaDataType.AlignedVector3, 0xDD22821F, 0xA22EA335, 0x1C75BCF1, 0x6D074437).Add(MetaDataType.Array, 0xCCAB9307, 0x38999564);
    internal static Schema TypeSchema() => new Schema(0xD98BB561).Add(MetaDataType.Hash, 0xE6E17F14)
        .Add(MetaDataType.Array, 0xF17E7F28, 0x018A3B1B, 0x069ADF93, 0x3C6F8844, 0x65E9D4EB);
    // RedFury's WorldAuxiliaryTests light schema, which the catalog light tests use.
    internal static Schema LightSchema() => new Schema(0xF54B227B)
        .Fixed(0x39A625E4, 12)
        .Fixed(0x5BDC13E3, 3)
        .Add(MetaDataType.UInt8, 0xE4447B12)
        .Add(MetaDataType.Single, 0xEFCD993D)
        .Add(MetaDataType.UInt32, 0x67D26872)
        .Add(MetaDataType.Int16, 0x29D7F7B0)
        .Add(MetaDataType.UInt8, 0x1CBBBE30)
        .Add(MetaDataType.UInt8, 0x951BDD14)
        .Add(MetaDataType.UInt32, 0x8609D52C)
        .Add(MetaDataType.Single, 0xCC6806E8)
        .Add(MetaDataType.Single, 0x2BB342BA)
        .Fixed(0x64B51E10, 16)
        .Fixed(0xF48DB3A6, 16)
        .Add(MetaDataType.UInt8, 0xDAE93379)
        .Add(MetaDataType.UInt8, 0xED7C0C96)
        .Add(MetaDataType.Int16, 0x8BD6DABF)
        .Add(MetaDataType.Single, 0x4BAA50C5)
        .Add(MetaDataType.Single, 0x291D3720)
        .Add(MetaDataType.Single, 0x78F8388F)
        .Fixed(0x8822FBCE, 3)
        .Add(MetaDataType.UInt8, 0x26542706)
        .Add(MetaDataType.Single, 0xB34D77F7)
        .Add(MetaDataType.Boolean, 0x6ACDA1EF)
        .Add(MetaDataType.Single, 0x65A03C8B)
        .Add(MetaDataType.Single, 0xA470B2E2)
        .Add(MetaDataType.UInt8, 0x4DF55F03)
        .Add(MetaDataType.UInt8, 0x73E32C64)
        .Add(MetaDataType.UInt8, 0xF7698288)
        .Add(MetaDataType.UInt8, 0x7B33E620)
        .Add(MetaDataType.Single, 0x38E6C28A)
        .Add(MetaDataType.Half, 0x4855CDE5)
        .Add(MetaDataType.Half, 0x0DA3D86E)
        .Add(MetaDataType.Single, 0x88A2B1FB)
        .Add(MetaDataType.Single, 0x9639A173)
        .Add(MetaDataType.UInt32, 0x93C52D2C)
        .Add(MetaDataType.AlignedVector3, 0x52A89335)
        .Add(MetaDataType.Single, 0x48FB2B93)
        .Add(MetaDataType.Single, 0x85E38C38)
        .Add(MetaDataType.Single, 0x3DDB9FA8)
        .Fixed(0x34DF9828, 12)
        .Fixed(0x8E6F0BA9, 12)
        .Add(MetaDataType.Single, 0x455C3938)
        .Add(MetaDataType.Single, 0xF8D9E344)
        .Add(MetaDataType.Single, 0xD0E057ED)
        .Fixed(0x2D3F79C0, 12)
        .Add(MetaDataType.UInt32, 0x402D6D92)
        .Add(MetaDataType.Single, 0xE23B9F08)
        .Add(MetaDataType.UInt32, 0x684C08C5)
        .Add(MetaDataType.Single, 0x345D14AD)
        .Add(MetaDataType.Single, 0x3F4C1BB0)
        .Add(MetaDataType.Single, 0x9C23D4E9)
        .Add(MetaDataType.Single, 0x383857EA)
        .Add(MetaDataType.Single, 0x8ABD8E7E)
        .Add(MetaDataType.Single, 0x5B239A55)
        .Add(MetaDataType.Single, 0xA968034C)
        .Add(MetaDataType.UInt8, 0x5148E7B3)
        .Add(MetaDataType.Boolean, 0x83161CBE)
        .Add(MetaDataType.Single, 0xC11AF51B)
        .Add(MetaDataType.Single, 0x53A339C3)
        .Add(MetaDataType.Single, 0x0F06E05A)
        .Add(MetaDataType.Single, 0x724AE3FF)
        .Add(MetaDataType.Single, 0x73D8B6CB)
        .Add(MetaDataType.Single, 0x2EBE653A)
        .Add(MetaDataType.Single, 0x208D587D)
        .Add(MetaDataType.Single, 0x2E0E4E3C)
        .Add(MetaDataType.Single, 0xB4B05CF2)
        .Add(MetaDataType.Single, 0x0963B563)
        .Add(MetaDataType.Single, 0x575E428D)
        .Add(MetaDataType.UInt32, 0x66657D69)
        .Add(MetaDataType.Single, 0xD08D1113)
        .Add(MetaDataType.Single, 0xA13C79EF)
        .Add(MetaDataType.AlignedVector3, 0x30ECA388)
        .Add(MetaDataType.UInt32, 0xCED22A4C);
    internal static Schema EntitySchema(bool mlo = false)
    {
        var s = new Schema(mlo ? 0x09CC28BEu : 0xCE501483u).Add(MetaDataType.Hash, 0xA023A02C)
            .Add(MetaDataType.UInt32, 0x67D26872, 0xA687AC89, 0xFFEC781A, 0x3C852527)
            .Add(MetaDataType.Guid, 0x1B60404D).Add(MetaDataType.AlignedVector3, 0x01166164).Add(MetaDataType.Vector4, 0x77DD4010)
            .Add(MetaDataType.Single, 0x9CA32637, 0x10FB7C42, 0xBF74DFA7, 0xCA974BCD).Add(MetaDataType.Int32, 0xD89231BD)
            .Add(MetaDataType.IntEnum, 0x6C8F1715, 0x2691F019).Add(MetaDataType.UInt8, 0x0DC5F270, 0x540CA436).Add(MetaDataType.Array, 0xF17E7F28);
        if (mlo) s.Add(MetaDataType.IntEnum, 0x951BDD14).Add(MetaDataType.UInt32, 0x8264E631, 0x1F837FB7, 0xE03B0CAA).Add(MetaDataType.Single, 0x15810E7F).Add(MetaDataType.Array, 0x53DF8649);
        return s;
    }
    internal static Schema ArchetypeSchema(uint type = 0x82D6FC83)
    {
        var s = new Schema(type).Add(MetaDataType.UInt64, 0xC067A638, 0x9A7B6E6D)
            .Add(MetaDataType.Single, 0xBF74DFA7, 0x82E8C5DE, 0xAD5D5B4C).Add(MetaDataType.UInt32, 0x67D26872, 0x8F215E15, 0x6C1523E4)
            .Add(MetaDataType.AlignedVector3, 0xD9EF8236, 0xE78AA618, 0xD61872FF)
            .Add(MetaDataType.Hash, 0xE6E17F14, 0x75D215A1, 0x19471791, 0xFC1FB6FB, 0xD3C717FC, 0x9A77C7C5)
            .Add(MetaDataType.IntEnum, 0x069004B2, 0x07D164A8).Add(MetaDataType.Array, 0xF17E7F28);
        if (type == 0x76B0C56C) s.Add(MetaDataType.UInt32, 0x8609D52C);
        if (type == 0x10506455) s.Add(MetaDataType.UInt32, 0xD607DE68).Add(MetaDataType.Array, 0xCCAB9307, 0xCD20D7A8, 0x89F7E992, 0x45BCB930, 0xAF9C3BD9, 0x8471928B, 0xEC8E962B);
        return s;
    }
}
