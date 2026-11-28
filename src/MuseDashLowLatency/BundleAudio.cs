using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NVorbis;

namespace MuseDashLowLatency
{
    /// <summary>
    /// 「圧縮したままメモリに置く」曲のために、アセットバンドルから FSB5 (Vorbis) を読み出して自前でデコードする。
    /// UnityFS (LZ4) → .resource 内の FSB5 → Ogg Vorbis に組み直し → NVorbis でデコード。
    /// </summary>
    internal static class BundleAudio
    {
        // ---------------- UnityFS ----------------

        /// <summary>バンドル内の .resource / .resS ノードの中身を返す。</summary>
        public static List<byte[]> ReadResourceNodes(string path)
        {
            byte[] f = File.ReadAllBytes(path);
            int p = 0;
            string sig = ReadCString(f, ref p);
            if (sig != "UnityFS") throw new Exception("UnityFS ではありません: " + sig);
            uint version = BE32(f, ref p);
            ReadCString(f, ref p); // unity version
            ReadCString(f, ref p); // revision
            long size = (long)BE64(f, ref p);
            int compSize = (int)BE32(f, ref p), uncompSize = (int)BE32(f, ref p);
            uint flags = BE32(f, ref p);
            if (version >= 7) p = (p + 15) & ~15;

            byte[] info;
            int infoPos = (flags & 0x80) != 0 ? (int)(f.Length - compSize) : p;
            info = Decompress(f, infoPos, compSize, uncompSize, (int)(flags & 0x3F));
            if ((flags & 0x80) == 0) p += compSize;
            if ((flags & 0x200) != 0) p = (p + 15) & ~15;

            int q = 16; // hash
            int blockCount = (int)BE32(info, ref q);
            var blocks = new List<(int u, int c, int fl)>();
            long total = 0;
            for (int i = 0; i < blockCount; i++)
            {
                int u = (int)BE32(info, ref q), c = (int)BE32(info, ref q);
                int fl = (info[q] << 8) | info[q + 1]; q += 2;
                blocks.Add((u, c, fl)); total += u;
            }
            var data = new byte[total];
            long dp = 0;
            foreach (var (u, c, fl) in blocks)
            {
                var d = Decompress(f, p, c, u, fl & 0x3F);
                Buffer.BlockCopy(d, 0, data, (int)dp, u);
                dp += u; p += c;
            }
            int nodeCount = (int)BE32(info, ref q);
            var result = new List<byte[]>();
            for (int i = 0; i < nodeCount; i++)
            {
                long off = (long)BE64(info, ref q), sz = (long)BE64(info, ref q);
                BE32(info, ref q);
                string name = ReadCString(info, ref q);
                if (name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase))
                {
                    var node = new byte[sz];
                    Buffer.BlockCopy(data, (int)off, node, 0, (int)sz);
                    result.Add(node);
                }
            }
            return result;
        }

        private static byte[] Decompress(byte[] src, int off, int compSize, int uncompSize, int type)
        {
            var dst = new byte[uncompSize];
            switch (type)
            {
                case 0: Buffer.BlockCopy(src, off, dst, 0, uncompSize); return dst;
                case 2: case 3: Lz4Decode(src, off, compSize, dst); return dst;
                default: throw new Exception($"未対応の圧縮形式 {type} (LZMA など)");
            }
        }

        private static void Lz4Decode(byte[] src, int ip, int len, byte[] dst)
        {
            int end = ip + len, op = 0;
            while (ip < end)
            {
                int token = src[ip++];
                int lit = token >> 4;
                if (lit == 15) { int b; do { b = src[ip++]; lit += b; } while (b == 255); }
                Buffer.BlockCopy(src, ip, dst, op, lit);
                ip += lit; op += lit;
                if (ip >= end) break;
                int offset = src[ip] | (src[ip + 1] << 8); ip += 2;
                int ml = token & 15;
                if (ml == 15) { int b; do { b = src[ip++]; ml += b; } while (b == 255); }
                ml += 4;
                int from = op - offset;
                if (offset >= ml) { Buffer.BlockCopy(dst, from, dst, op, ml); op += ml; }
                else for (int i = 0; i < ml; i++) dst[op++] = dst[from + i];
            }
        }

        private static string ReadCString(byte[] b, ref int p)
        {
            int s = p; while (b[p] != 0) p++;
            string r = Encoding.UTF8.GetString(b, s, p - s); p++; return r;
        }
        private static uint BE32(byte[] b, ref int p) { uint v = (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]); p += 4; return v; }
        private static ulong BE64(byte[] b, ref int p) { ulong hi = BE32(b, ref p), lo = BE32(b, ref p); return hi << 32 | lo; }

        // ---------------- FSB5 ----------------

        public sealed class FsbSample
        {
            public int Frequency, Channels;
            public long Samples;
            public uint VorbisCrc;
            public byte[] Data;
        }

        private static readonly int[] FreqTable = { 0, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000 };

        /// <summary>resource ノード内のすべての FSB5 (Vorbis) サンプルを列挙。</summary>
        public static IEnumerable<FsbSample> FindFsbSamples(byte[] res)
        {
            for (int pos = 0; pos + 64 < res.Length; )
            {
                if (!(res[pos] == 'F' && res[pos + 1] == 'S' && res[pos + 2] == 'B' && res[pos + 3] == '5')) { pos++; continue; }
                int version = BitConverter.ToInt32(res, pos + 4);
                int numSamples = BitConverter.ToInt32(res, pos + 8);
                int shSize = BitConverter.ToInt32(res, pos + 12);
                int nameSize = BitConverter.ToInt32(res, pos + 16);
                int dataSize = BitConverter.ToInt32(res, pos + 20);
                int mode = BitConverter.ToInt32(res, pos + 24);
                int hdr = version == 0 ? 0x40 : 0x3C;
                int dataStart = pos + hdr + shSize + nameSize;
                int q = pos + hdr;
                var list = new List<(FsbSample s, int off)>();
                for (int i = 0; i < numSamples; i++)
                {
                    ulong raw = BitConverter.ToUInt64(res, q); q += 8;
                    bool next = (raw & 1) != 0;
                    var s = new FsbSample
                    {
                        Frequency = FreqTable[Math.Min((int)((raw >> 1) & 0xF), FreqTable.Length - 1)],
                        Channels = (int)((raw >> 5) & 1) + 1,
                        Samples = (long)((raw >> 34) & 0x3FFFFFFF)
                    };
                    int off = (int)((raw >> 6) & 0x0FFFFFFF) * 16;
                    while (next)
                    {
                        uint c = BitConverter.ToUInt32(res, q); q += 4;
                        next = (c & 1) != 0;
                        int csz = (int)((c >> 1) & 0xFFFFFF), ctype = (int)((c >> 25) & 0x7F);
                        if (ctype == 1) s.Channels = res[q];
                        else if (ctype == 2) s.Frequency = BitConverter.ToInt32(res, q);
                        else if (ctype == 11) s.VorbisCrc = BitConverter.ToUInt32(res, q);
                        q += csz;
                    }
                    list.Add((s, off));
                }
                for (int i = 0; i < list.Count; i++)
                {
                    int st = list[i].off, en = i + 1 < list.Count ? list[i + 1].off : dataSize;
                    var s = list[i].s;
                    s.Data = new byte[en - st];
                    Buffer.BlockCopy(res, dataStart + st, s.Data, 0, en - st);
                    if (mode == 15) yield return s;
                }
                pos = dataStart + dataSize;
            }
        }

        // ---------------- Vorbis ----------------

        private static Dictionary<uint, (int bs, int bl, byte[] setup)> _setups;

        private static Dictionary<uint, (int bs, int bl, byte[] setup)> Setups()
        {
            if (_setups != null) return _setups;
            var d = new Dictionary<uint, (int bs, int bl, byte[] setup)>();
            using var st = typeof(BundleAudio).Assembly.GetManifestResourceStream("MuseDashLowLatency.vorbis_setups.bin");
            using var br = new BinaryReader(st);
            if (Encoding.ASCII.GetString(br.ReadBytes(4)) != "FSBV") throw new Exception("vorbis_setups.bin が壊れています");
            int n = br.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                uint crc = br.ReadUInt32(); int bs = br.ReadUInt16(), bl = br.ReadUInt16(); int len = br.ReadInt32();
                d[crc] = (bs, bl, br.ReadBytes(len));
            }
            return _setups = d;
        }

        public static bool HasSetup(uint crc) => Setups().ContainsKey(crc);

        /// <summary>FSB5 Vorbis サンプルをインターリーブ float PCM にデコード。</summary>
        public static float[] Decode(FsbSample s)
        {
            if (!Setups().TryGetValue(s.VorbisCrc, out var h)) throw new Exception($"未知の Vorbis 設定 (crc={s.VorbisCrc})");
            var ogg = BuildOgg(s, h.bs, h.bl, h.setup);
            using var reader = new VorbisReader(new MemoryStream(ogg), true);
            long total = s.Samples * s.Channels;
            var pcm = new float[total];
            long got = 0;
            var buf = new float[4096 * s.Channels];
            int n;
            while (got < total && (n = reader.ReadSamples(buf, 0, buf.Length)) > 0)
            {
                int c = (int)Math.Min(n, total - got);
                Array.Copy(buf, 0, pcm, got, c);
                got += c;
            }
            return pcm;
        }

        private static byte[] BuildOgg(FsbSample s, int bs, int bl, byte[] setup)
        {
            var ms = new MemoryStream();
            int page = 0;
            const int serial = 1;

            // 識別ヘッダ
            var id = new MemoryStream();
            id.WriteByte(1); id.Write(Encoding.ASCII.GetBytes("vorbis"));
            id.Write(BitConverter.GetBytes(0));
            id.WriteByte((byte)s.Channels);
            id.Write(BitConverter.GetBytes(s.Frequency));
            id.Write(BitConverter.GetBytes(0)); id.Write(BitConverter.GetBytes(0)); id.Write(BitConverter.GetBytes(0));
            id.WriteByte((byte)(Log2(bs) | (Log2(bl) << 4)));
            id.WriteByte(1);
            WritePage(ms, new List<byte[]> { id.ToArray() }, 0, 0x02, serial, page++);

            // コメントヘッダ + 設定ヘッダ
            var cm = new MemoryStream();
            cm.WriteByte(3); cm.Write(Encoding.ASCII.GetBytes("vorbis"));
            var vendor = Encoding.ASCII.GetBytes("AsioDash");
            cm.Write(BitConverter.GetBytes(vendor.Length)); cm.Write(vendor);
            cm.Write(BitConverter.GetBytes(0));
            cm.WriteByte(1);
            WritePage(ms, new List<byte[]> { cm.ToArray(), setup }, 0, 0, serial, page++);

            // 音声パケット (FSB5: [u16 サイズ][パケット] の繰り返し)。libvorbis エンコーダは mode0=短, mode1=長
            var d = s.Data;
            int p = 0;
            long granule = 0; int prev = 0;
            var pending = new List<byte[]>();
            int pendingBytes = 0;
            while (p + 2 <= d.Length)
            {
                int size = d[p] | (d[p + 1] << 8); p += 2;
                if (size == 0 || p + size > d.Length) break;
                var pkt = new byte[size];
                Buffer.BlockCopy(d, p, pkt, 0, size); p += size;
                int block = ((pkt[0] >> 1) & 1) != 0 ? bl : bs;
                granule = prev != 0 ? granule + (block + prev) / 4 : 0;
                prev = block;
                pending.Add(pkt); pendingBytes += size;
                bool last = !(p + 2 <= d.Length) || (d[p] | (d[p + 1] << 8)) == 0;
                if (pendingBytes > 4000 || pending.Count >= 200 || last)
                {
                    long g = last ? Math.Min(granule, s.Samples) : granule;
                    WritePage(ms, pending, g, (byte)(last ? 0x04 : 0), serial, page++);
                    pending.Clear(); pendingBytes = 0;
                }
            }
            return ms.ToArray();
        }

        private static int Log2(int v) { int r = 0; while ((1 << r) < v) r++; return r; }

        private static void WritePage(Stream o, List<byte[]> packets, long granule, byte type, int serial, int seq)
        {
            var lacing = new List<byte>();
            foreach (var pk in packets)
            {
                int n = pk.Length;
                while (n >= 255) { lacing.Add(255); n -= 255; }
                lacing.Add((byte)n);
            }
            if (lacing.Count > 255) throw new Exception("Ogg ページが大きすぎます");
            var h = new byte[27 + lacing.Count];
            Encoding.ASCII.GetBytes("OggS").CopyTo(h, 0);
            h[4] = 0; h[5] = type;
            BitConverter.GetBytes(granule).CopyTo(h, 6);
            BitConverter.GetBytes(serial).CopyTo(h, 14);
            BitConverter.GetBytes(seq).CopyTo(h, 18);
            h[26] = (byte)lacing.Count;
            lacing.CopyTo(h, 27);
            uint crc = 0;
            crc = Crc(crc, h, 0, h.Length);
            foreach (var pk in packets) crc = Crc(crc, pk, 0, pk.Length);
            BitConverter.GetBytes(crc).CopyTo(h, 22);
            o.Write(h, 0, h.Length);
            foreach (var pk in packets) o.Write(pk, 0, pk.Length);
        }

        private static uint[] _crcTable;
        private static uint Crc(uint crc, byte[] b, int off, int len)
        {
            if (_crcTable == null)
            {
                var t = new uint[256];
                for (uint i = 0; i < 256; i++)
                {
                    uint r = i << 24;
                    for (int k = 0; k < 8; k++) r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
                    t[i] = r;
                }
                _crcTable = t;
            }
            for (int i = 0; i < len; i++) crc = (crc << 8) ^ _crcTable[((crc >> 24) ^ b[off + i]) & 0xFF];
            return crc;
        }
    }
}
