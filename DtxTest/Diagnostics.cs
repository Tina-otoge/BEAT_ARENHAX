using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using BeatArenhax;
using BeatArenhax.Audio;
using BeatArenhax.CustomAvatars;
using BeatArenhax.CustomSongs;

// Command-line diagnostics: FBX/avatar inspection commands and the library convert/folders/play modes.
internal partial class Program
{
    private static readonly Dictionary<string, Func<string, int>> FbxCommands = new(StringComparer.Ordinal)
    {
        ["fbx-skin-check"] = FbxSkinCheck,
        ["fbx-far"] = FbxFar,
        ["fbx-coverage"] = FbxCoverage,
        ["fbx-dup"] = FbxDup,
        ["fbx-weights"] = FbxWeights,
        ["fbx-map"] = FbxMap,
        ["fbx-rest"] = FbxRest,
        ["fbx-bind"] = FbxBind,
        ["fbx-clusters"] = FbxClusters,
    };

    // The raw FBX object graph the fbx-* commands inspect: objects by id and the "OO" connections
    // between them, without any of the importer's interpretation.
    private sealed class FbxGraph
    {
        public readonly Dictionary<long, FbxNode> Models = [];
        public readonly Dictionary<long, FbxNode> Deformers = [];
        public readonly Dictionary<long, FbxNode> Geometries = [];
        public readonly Dictionary<long, long> BoneOf = [];                 // cluster -> bone model
        public readonly Dictionary<long, List<long>> ClustersOf = [];       // deformer -> child deformers
        public readonly Dictionary<long, long> SkinOfGeometry = [];         // geometry -> skin deformer
        public readonly Dictionary<long, List<long>> GeometriesOf = [];     // model -> geometries

        public static FbxGraph Read(string path)
        {
            FbxNode fbx = FbxReader.Read(File.ReadAllBytes(path));
            FbxNode objects = fbx.Child("Objects");
            FbxNode connections = fbx.Child("Connections");
            FbxGraph graph = new();
            foreach (FbxNode node in objects.Children)
            {
                long id = node.Long(0);
                if (node.Name == "Model") graph.Models[id] = node;
                else if (node.Name == "Deformer") graph.Deformers[id] = node;
                else if (node.Name == "Geometry") graph.Geometries[id] = node;
            }
            foreach (FbxNode c in connections.ChildrenNamed("C"))
            {
                long child = c.Long(1), parent = c.Long(2);
                if (c.Text(0) != "OO") continue;
                if (graph.Models.ContainsKey(child) && graph.Deformers.ContainsKey(parent)) graph.BoneOf[parent] = child;
                else if (graph.Deformers.TryGetValue(child, out FbxNode d) && graph.Geometries.ContainsKey(parent))
                {
                    if (d.Text(2) == "Skin") graph.SkinOfGeometry[parent] = child;
                }
                else if (graph.Deformers.ContainsKey(child) && graph.Deformers.ContainsKey(parent))
                    Add(graph.ClustersOf, parent, child);
                else if (graph.Geometries.ContainsKey(child) && graph.Models.ContainsKey(parent))
                    Add(graph.GeometriesOf, parent, child);
            }
            return graph;
        }

        private static void Add(Dictionary<long, List<long>> map, long key, long value)
        {
            if (!map.TryGetValue(key, out List<long> list)) map[key] = list = [];
            list.Add(value);
        }
    }

    private static GltfDocument LoadAvatarDocument(string path) =>
        CustomAvatarModel.Load(Path.GetDirectoryName(path), path).Document;

    private static int FbxSkinCheck(string path)
    {
        GltfDocument d = LoadAvatarDocument(path);
        for (int n = 0; n < d.Nodes.Count; n++)
        {
            GltfDocument.Node node = d.Nodes[n];
            if (node.Mesh < 0) continue;
            GltfDocument.Mesh mesh = d.Meshes[node.Mesh];
            Console.WriteLine($"NODE '{node.Name}' skin={node.Skin}");
            foreach (GltfDocument.Primitive p in mesh.Primitives)
            {
                if (!p.Attributes.TryGetValue("JOINTS_0", out int ja)) { Console.WriteLine("  no joints"); continue; }
                float[] joints = d.ReadFloats(ja, out int vcount);
                float[] weights = d.ReadFloats(p.Attributes["WEIGHTS_0"], out _);
                int jointCount = node.Skin >= 0 ? d.Skins[node.Skin].Joints.Length : 0;
                float maxJoint = -1;
                int zeroSum = 0, outOfRange = 0;
                Dictionary<int, float> totals = [];
                for (int v = 0; v < vcount; v++)
                {
                    float sum = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        float w = weights[(v * 4) + k];
                        sum += w;
                        if (w <= 0f) continue;
                        int joint = (int)joints[(v * 4) + k];
                        maxJoint = Math.Max(maxJoint, joint);
                        if (joint >= jointCount) outOfRange++;
                        totals[joint] = totals.TryGetValue(joint, out float t) ? t + w : w;
                    }
                    if (sum <= 0.0001f) zeroSum++;
                }
                Console.WriteLine($"  prim verts={vcount} joints={jointCount} maxIdx={maxJoint} outOfRange={outOfRange} zeroWeightVerts={zeroSum}");
                foreach ((int joint, float total) in totals.OrderByDescending(p => p.Value).Take(6))
                {
                    string bone = joint < jointCount ? d.Nodes[d.Skins[node.Skin].Joints[joint]].Name : "<oob>";
                    Console.WriteLine($"    joint {joint} '{bone}' totalWeight={total:0.#}");
                }
            }
        }
        return 0;
    }

    // For every joint, the greatest distance from a vertex it influences to that joint's bind
    // position. A joint far from the geometry it drives makes those vertices swing around a
    // distant pivot once the rig is posed, which looks like spikes.
    private static int FbxFar(string path)
    {
        GltfDocument d = LoadAvatarDocument(path);
        List<(string Node, string Bone, double Max, int Count)> rows = [];
        for (int n = 0; n < d.Nodes.Count; n++)
        {
            GltfDocument.Node node = d.Nodes[n];
            if (node.Skin < 0) continue;
            GltfDocument.Skin skin = d.Skins[node.Skin];
            double[][] bind = new double[skin.Joints.Length][];
            for (int j = 0; j < skin.Joints.Length; j++) bind[j] = InvertColumnMajor(skin.InverseBindMatrices, j * 16);
            foreach (GltfDocument.Primitive p in d.Meshes[node.Mesh].Primitives)
            {
                if (!p.Attributes.TryGetValue("JOINTS_0", out int ja)) continue;
                float[] pos = d.ReadFloats(p.Attributes["POSITION"], out int vc);
                float[] joints = d.ReadFloats(ja, out _);
                float[] weights = d.ReadFloats(p.Attributes["WEIGHTS_0"], out _);
                double[] worst = new double[skin.Joints.Length];
                int[] counts = new int[skin.Joints.Length];
                for (int v = 0; v < vc; v++)
                    for (int k = 0; k < 4; k++)
                    {
                        if (weights[(v * 4) + k] <= 0.05f) continue;
                        int j = (int)joints[(v * 4) + k];
                        double[] b = bind[j];
                        double dist = Math.Sqrt(Math.Pow(b[12] - pos[v * 3], 2)
                            + Math.Pow(b[13] - pos[(v * 3) + 1], 2) + Math.Pow(b[14] - pos[(v * 3) + 2], 2));
                        if (dist > worst[j]) worst[j] = dist;
                        counts[j]++;
                    }
                for (int j = 0; j < skin.Joints.Length; j++)
                    if (counts[j] > 0) rows.Add((node.Name, d.Nodes[skin.Joints[j]].Name, worst[j], counts[j]));
            }
        }
        foreach ((string node, string bone, double max, int count) in rows.OrderByDescending(r => r.Max).Take(14))
            Console.WriteLine($"  {max,8:0.#}  '{bone}' in {node} verts={count}");
        return 0;
    }

    private static int FbxCoverage(string path)
    {
        FbxGraph g = FbxGraph.Read(path);
        foreach ((long geomId, long skinId) in g.SkinOfGeometry)
        {
            if (!g.ClustersOf.TryGetValue(skinId, out List<long> list)) continue;
            int verts = (g.Geometries[geomId].Child("Vertices")?.Doubles().Length / 3) ?? 0;
            double[] total = new double[verts];
            int unbound = 0;
            foreach (long cluster in list)
            {
                if (!g.BoneOf.TryGetValue(cluster, out long bone))
                {
                    unbound++;
                    continue;
                }
                double[] values = g.Deformers[cluster].Child("Weights")?.Doubles() ?? [];
                int[] indexes = g.Deformers[cluster].Child("Indexes")?.Ints() ?? [];
                for (int i = 0; i < Math.Min(indexes.Length, values.Length); i++)
                    if (indexes[i] >= 0 && indexes[i] < verts) total[indexes[i]] += values[i];
            }
            int zero = 0, partial = 0;
            for (int i = 0; i < verts; i++)
            {
                if (total[i] <= 1e-6) zero++;
                else if (Math.Abs(total[i] - 1.0) > 0.01) partial++;
            }
            // Which bone each cluster points at, in order, to see what joint 0 would be.
            List<string> names = [];
            foreach (long cluster in list)
                names.Add(g.BoneOf.TryGetValue(cluster, out long b) && g.Models.ContainsKey(b) ? g.Models[b].Text(1) : "<none>");
            Console.WriteLine($"geom {geomId}: verts={verts} clusters={list.Count} unbound={unbound} zeroWeight={zero} partialWeight={partial}");
            Console.WriteLine($"  joint0='{(names.Count > 0 ? names[0] : "-")}' joint1='{(names.Count > 1 ? names[1] : "-")}'");
        }
        return 0;
    }

    // Two clusters bound to the same bone would create two joints for one node; a vertex weighted
    // to either then smears between two different bind matrices.
    private static int FbxDup(string path)
    {
        FbxGraph g = FbxGraph.Read(path);
        foreach ((long skinId, List<long> list) in g.ClustersOf)
        {
            if (g.Deformers[skinId].Text(2) != "Skin") continue;
            Dictionary<long, int> seen = [];
            foreach (long cluster in list)
            {
                if (!g.BoneOf.TryGetValue(cluster, out long bone)) { Console.WriteLine($"  skin {skinId}: cluster {cluster} has NO bone"); continue; }
                seen[bone] = seen.TryGetValue(bone, out int c) ? c + 1 : 1;
            }
            foreach ((long bone, int count) in seen)
                if (count > 1) Console.WriteLine($"skin {skinId}: bone '{g.Models[bone].Text(1)}' has {count} clusters");
        }
        return 0;
    }

    private static int FbxWeights(string path)
    {
        GltfDocument d = LoadAvatarDocument(path);
        for (int n = 0; n < d.Nodes.Count; n++)
        {
            GltfDocument.Node node = d.Nodes[n];
            if (node.Skin < 0) continue;
            GltfDocument.Skin skin = d.Skins[node.Skin];
            float[] ibm = skin.InverseBindMatrices;
            double[][] bindPos = new double[skin.Joints.Length][];
            for (int j = 0; j < skin.Joints.Length; j++) bindPos[j] = InvertColumnMajor(ibm, j * 16);
            foreach (GltfDocument.Primitive p in node.Skin == d.Nodes[n].Skin ? d.Meshes[node.Mesh].Primitives : [])
            {
                if (!p.Attributes.TryGetValue("JOINTS_0", out int ja)) continue;
                float[] positions = d.ReadFloats(p.Attributes["POSITION"], out int vcount);
                float[] joints = d.ReadFloats(ja, out _);
                float[] weights = d.ReadFloats(p.Attributes["WEIGHTS_0"], out _);
                int far = 0;
                Console.WriteLine($"NODE '{node.Name}' prim verts={vcount}");
                for (int v = 0; v < vcount; v++)
                {
                    double px = positions[v * 3], py = positions[(v * 3) + 1], pz = positions[(v * 3) + 2];
                    double worst = 0;
                    int worstJoint = -1;
                    string report = "";
                    for (int k = 0; k < 4; k++)
                    {
                        float w = weights[(v * 4) + k];
                        if (w <= 0f) continue;
                        int j = (int)joints[(v * 4) + k];
                        double[] b = bindPos[j];
                        double dist = Math.Sqrt(Math.Pow(b[12] - px, 2) + Math.Pow(b[13] - py, 2) + Math.Pow(b[14] - pz, 2));
                        report += $" {d.Nodes[skin.Joints[j]].Name}:{w:0.##}@{dist:0.#}";
                        if (dist > worst) { worst = dist; worstJoint = j; }
                    }
                    // A vertex far from every joint that influences it smears toward those joints.
                    if (worst > 12 && far++ < 8)
                        Console.WriteLine($"  v{v} pos=({px:0.#},{py:0.#},{pz:0.#}) far={worst:0.#} j={worstJoint}{report}");
                }
                if (far > 0) Console.WriteLine($"  total verts far from their joints: {far}");
            }
        }
        return 0;
    }

    private static int FbxMap(string path)
    {
        FbxGraph g = FbxGraph.Read(path);
        foreach ((long modelId, List<long> list) in g.GeometriesOf)
        {
            FbxNode geometry = g.Geometries[list[0]];
            int rawCount = (geometry.Child("Vertices")?.Doubles().Length / 3) ?? 0;
            int polyCount = geometry.Child("PolygonVertexIndex")?.Ints().Length ?? 0;
            Console.WriteLine($"model '{g.Models[modelId].Text(1)}' geoms={list.Count} verts={rawCount} corners={polyCount} name='{geometry.Text(1)}'");
        }
        return 0;
    }

    private static int FbxRest(string path)
    {
        GltfDocument d = LoadAvatarDocument(path);
        for (int n = 0; n < d.Nodes.Count; n++)
        {
            GltfDocument.Node node = d.Nodes[n];
            if (node.Skin < 0) continue;
            GltfDocument.Skin skin = d.Skins[node.Skin];
            float[] ibm = skin.InverseBindMatrices;
            Console.WriteLine($"NODE '{node.Name}' joints={skin.Joints.Length}");
            for (int j = 0; j < skin.Joints.Length; j++)
            {
                int nodeIndex = skin.Joints[j];
                double[] bind = InvertColumnMajor(ibm, j * 16);
                double[] global = GlobalOf(d, nodeIndex);
                double worst = 0;
                for (int k = 0; k < 16; k++) worst = Math.Max(worst, Math.Abs(bind[k] - global[k]));
                if (worst > 0.01)
                    Console.WriteLine($"  MISMATCH j{j} '{d.Nodes[nodeIndex].Name}' diff={worst:0.###} " +
                        $"bindT=({bind[12]:0.##},{bind[13]:0.##},{bind[14]:0.##}) globalT=({global[12]:0.##},{global[13]:0.##},{global[14]:0.##})");
            }
        }
        return 0;
    }

    private static int FbxBind(string path)
    {
        GltfDocument d = LoadAvatarDocument(path);
        for (int n = 0; n < d.Nodes.Count; n++)
        {
            GltfDocument.Node node = d.Nodes[n];
            if (node.Skin < 0) continue;
            GltfDocument.Skin skin = d.Skins[node.Skin];
            float[] ibm = skin.InverseBindMatrices;
            Console.WriteLine($"NODE '{node.Name}' joints={skin.Joints.Length}");
            for (int j = 0; j < skin.Joints.Length; j++)
            {
                double[] b = InvertColumnMajor(ibm, j * 16);
                Console.WriteLine($"  j{j,2} '{d.Nodes[skin.Joints[j]].Name}' bindPos=({b[12]:0.##},{b[13]:0.##},{b[14]:0.##}) " +
                    $"scale=({Math.Sqrt((b[0] * b[0]) + (b[1] * b[1]) + (b[2] * b[2])):0.###},{Math.Sqrt((b[4] * b[4]) + (b[5] * b[5]) + (b[6] * b[6])):0.###},{Math.Sqrt((b[8] * b[8]) + (b[9] * b[9]) + (b[10] * b[10])):0.###})");
            }
        }
        return 0;
    }

    private static int FbxClusters(string path)
    {
        FbxGraph g = FbxGraph.Read(path);
        foreach ((long skinId, List<long> list) in g.ClustersOf)
        {
            Console.WriteLine($"SKIN {skinId} clusters={list.Count}");
            if (list.Count > 60) continue;
            foreach (long cluster in list)
            {
                double[] link = g.Deformers[cluster].Child("TransformLink")?.Doubles() ?? [];
                string bone = g.BoneOf.TryGetValue(cluster, out long b) && g.Models.ContainsKey(b) ? g.Models[b].Text(1) : "<none>";
                Console.WriteLine($"  cluster={cluster} bone='{bone}' link={(link.Length == 16 ? $"{link[12]:0.##},{link[13]:0.##},{link[14]:0.##}" : "<none>")}");
            }
        }
        return 0;
    }

    // Library modes: <songRoot> [outDir] [convert|folders|play] [play folder substring].
    private static int RunLibrary(string[] args)
    {
        string root = args[0];
        string outDir = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "dtxtest");
        string mode = args.Length > 2 ? args[2] : "convert";
        _ = Directory.CreateDirectory(outDir);
        Settings settings = new();
        SongLibrary library = new();
        Stopwatch stopwatch = Stopwatch.StartNew();
        library.Scan(root, settings, Path.Combine(outDir, "ids.txt"));
        Console.WriteLine($"Scanned {library.Songs.Count} songs in {stopwatch.ElapsedMilliseconds} ms, {library.Warnings.Count} warnings");
        foreach (string warning in library.Warnings.Take(20)) Console.WriteLine("  WARN " + warning);

        if (mode == "folders")
        {
            foreach (CustomSong song in library.Songs)
                Console.WriteLine($"{song.RelativeFolder}\t{song.DisplayFolderName}");
            return library.Warnings.Count == 0 ? 0 : 1;
        }

        if (mode == "play")
        {
            using CustomAudioEngine engine = new(settings, Console.WriteLine);
            CustomSong song = library.Songs.First(item => item.Folder.Contains(args.Length > 3 ? args[3] : "Ave Mujica"));
            ConvertedChart chart = engine.ArmSelectedChart(song, 0).Chart;
            _ = engine.StartSong(1f);
            Stopwatch start = Stopwatch.StartNew();
            double last = -1;
            for (int i = 0; i < 40; i++)
            {
                Thread.Sleep(50);
                double songTime = engine.Mixer.SongTimeMs;
                Console.WriteLine($"wall {start.ElapsedMilliseconds,6} song {songTime,8:0.0} delta {(last < 0 ? 0 : songTime - last),6:0.0}");
                last = songTime;
                if (i % 5 == 0) engine.PlayChip(chart.Notes.First(note => note.Playable).WavId, 1f);
            }
            engine.Mixer.PauseSong();
            Thread.Sleep(300);
            Console.WriteLine("paused at " + engine.Mixer.SongTimeMs);
            Thread.Sleep(300);
            Console.WriteLine("paused still " + engine.Mixer.SongTimeMs);
            engine.Mixer.ResumeSong();
            Thread.Sleep(300);
            Console.WriteLine("resumed " + engine.Mixer.SongTimeMs);
            engine.Mixer.StopSong();
            return 0;
        }

        int ok = 0, fail = 0, idx = 0;
        long totalPlayable = 0, totalAuto = 0;
        Dictionary<string, double> durationCache = [];
        double duration(string path)
        {
            lock (durationCache)
            {
                if (durationCache.TryGetValue(path, out double cachedDuration)) return cachedDuration;
            }
            _ = AudioDecoder.TryGetDurationMs(path, out double decodedDuration, out _);
            lock (durationCache) durationCache[path] = decodedDuration;
            return decodedDuration;
        }
        foreach (CustomSong song in library.Songs)
        {
            try
            {
                IReadOnlyList<CustomSongChart> visible = CustomChartSelection.Select(song.Charts, settings.DifficultiesCut);
                bool write = idx < 3 || song.Folder.Contains("Ave Mujica - Ave Mujica");
                for (int index = 0; index < visible.Count; index++)
                {
                    ConvertedCustomChart conv = song.GetConvertedChart(settings, duration, index);
                    ConvertedChart chart = conv.Chart;
                    foreach (string warning in chart.Warnings) Console.WriteLine($"WARN {song.Folder} L{conv.Definition.SetIndex}: {warning}");
                    totalPlayable += chart.PlayableCount;
                    totalAuto += chart.AutoCount;
                    if (!write) continue;
                    string baseName = Path.Combine(outDir, $"song{idx}_{index}");
                    File.WriteAllBytes(baseName + ".mid", chart.Midi);
                    File.WriteAllText(baseName + "_param.json", conv.ParamJson);
                    Console.WriteLine($"[{song.Id}] {song.Title} / {song.Artist}  {conv.Definition.Label} ({conv.Definition.DLevel}) {chart.PlayableCount}+{chart.AutoCount}auto, "
                        + $"len {chart.LengthMs / 1000:0.0}s, sched {chart.Schedule.Count} -> {baseName}");
                }
                ok++;
                idx++;
                song.ReleaseConverted();
            }
            catch (Exception e)
            {
                fail++;
                Console.WriteLine("FAIL " + song.Folder + ": " + e);
            }
        }
        Console.WriteLine($"Converted ok={ok} fail={fail} in {stopwatch.ElapsedMilliseconds} ms; avg playable {(ok > 0 ? totalPlayable / ok : 0)}, avg auto {(ok > 0 ? totalAuto / ok : 0)}");
        return fail == 0 ? 0 : 1;
    }

    private static double[] GlobalOf(GltfDocument d, int index)
    {
        GltfDocument.Node node = d.Nodes[index];
        double[] local = new double[16];
        float[] t = node.Translation ?? [0, 0, 0];
        float[] r = node.Rotation ?? [0, 0, 0, 1];
        float[] s = node.Scale ?? [1, 1, 1];
        double x = r[0], y = r[1], z = r[2], w = r[3];
        local[0] = (1 - (2 * ((y * y) + (z * z)))) * s[0];
        local[1] = 2 * ((x * y) + (z * w)) * s[0];
        local[2] = 2 * ((x * z) - (y * w)) * s[0];
        local[4] = 2 * ((x * y) - (z * w)) * s[1];
        local[5] = (1 - (2 * ((x * x) + (z * z)))) * s[1];
        local[6] = 2 * ((y * z) + (x * w)) * s[1];
        local[8] = 2 * ((x * z) + (y * w)) * s[2];
        local[9] = 2 * ((y * z) - (x * w)) * s[2];
        local[10] = (1 - (2 * ((x * x) + (y * y)))) * s[2];
        local[12] = t[0];
        local[13] = t[1];
        local[14] = t[2];
        local[15] = 1;
        if (node.Parent < 0 || node.Parent == index) return local;
        double[] parent = GlobalOf(d, node.Parent);
        double[] result = new double[16];
        for (int c = 0; c < 4; c++)
            for (int row = 0; row < 4; row++)
            {
                double sum = 0;
                for (int k = 0; k < 4; k++) sum += parent[(k * 4) + row] * local[(c * 4) + k];
                result[(c * 4) + row] = sum;
            }
        return result;
    }

    private static double[] InvertColumnMajor(float[] m, int offset)
    {
        double[] a = new double[16];
        for (int i = 0; i < 16; i++) a[i] = m[offset + i];
        double[] inv = new double[16];
        inv[0] = (a[5] * a[10] * a[15]) - (a[5] * a[11] * a[14]) - (a[9] * a[6] * a[15]) + (a[9] * a[7] * a[14]) + (a[13] * a[6] * a[11]) - (a[13] * a[7] * a[10]);
        inv[4] = (-a[4] * a[10] * a[15]) + (a[4] * a[11] * a[14]) + (a[8] * a[6] * a[15]) - (a[8] * a[7] * a[14]) - (a[12] * a[6] * a[11]) + (a[12] * a[7] * a[10]);
        inv[8] = (a[4] * a[9] * a[15]) - (a[4] * a[11] * a[13]) - (a[8] * a[5] * a[15]) + (a[8] * a[7] * a[13]) + (a[12] * a[5] * a[11]) - (a[12] * a[7] * a[9]);
        inv[12] = (-a[4] * a[9] * a[14]) + (a[4] * a[10] * a[13]) + (a[8] * a[5] * a[14]) - (a[8] * a[6] * a[13]) - (a[12] * a[5] * a[10]) + (a[12] * a[6] * a[9]);
        inv[1] = (-a[1] * a[10] * a[15]) + (a[1] * a[11] * a[14]) + (a[9] * a[2] * a[15]) - (a[9] * a[3] * a[14]) - (a[13] * a[2] * a[11]) + (a[13] * a[3] * a[10]);
        inv[5] = (a[0] * a[10] * a[15]) - (a[0] * a[11] * a[14]) - (a[8] * a[2] * a[15]) + (a[8] * a[3] * a[14]) + (a[12] * a[2] * a[11]) - (a[12] * a[3] * a[10]);
        inv[9] = (-a[0] * a[9] * a[15]) + (a[0] * a[11] * a[13]) + (a[8] * a[1] * a[15]) - (a[8] * a[3] * a[13]) - (a[12] * a[1] * a[11]) + (a[12] * a[3] * a[9]);
        inv[13] = (a[0] * a[9] * a[14]) - (a[0] * a[10] * a[13]) - (a[8] * a[1] * a[14]) + (a[8] * a[2] * a[13]) + (a[12] * a[1] * a[10]) - (a[12] * a[2] * a[9]);
        inv[2] = (a[1] * a[6] * a[15]) - (a[1] * a[7] * a[14]) - (a[5] * a[2] * a[15]) + (a[5] * a[3] * a[14]) + (a[13] * a[2] * a[7]) - (a[13] * a[3] * a[6]);
        inv[6] = (-a[0] * a[6] * a[15]) + (a[0] * a[7] * a[14]) + (a[4] * a[2] * a[15]) - (a[4] * a[3] * a[14]) - (a[12] * a[2] * a[7]) + (a[12] * a[3] * a[6]);
        inv[10] = (a[0] * a[5] * a[15]) - (a[0] * a[7] * a[13]) - (a[4] * a[1] * a[15]) + (a[4] * a[3] * a[13]) + (a[12] * a[1] * a[7]) - (a[12] * a[3] * a[5]);
        inv[14] = (-a[0] * a[5] * a[14]) + (a[0] * a[6] * a[13]) + (a[4] * a[1] * a[14]) - (a[4] * a[2] * a[13]) - (a[12] * a[1] * a[6]) + (a[12] * a[2] * a[5]);
        inv[3] = (-a[1] * a[6] * a[11]) + (a[1] * a[7] * a[10]) + (a[5] * a[2] * a[11]) - (a[5] * a[3] * a[10]) - (a[9] * a[2] * a[7]) + (a[9] * a[3] * a[6]);
        inv[7] = (a[0] * a[6] * a[11]) - (a[0] * a[7] * a[10]) - (a[4] * a[2] * a[11]) + (a[4] * a[3] * a[10]) + (a[8] * a[2] * a[7]) - (a[8] * a[3] * a[6]);
        inv[11] = (-a[0] * a[5] * a[11]) + (a[0] * a[7] * a[9]) + (a[4] * a[1] * a[11]) - (a[4] * a[3] * a[9]) - (a[8] * a[1] * a[7]) + (a[8] * a[3] * a[5]);
        inv[15] = (a[0] * a[5] * a[10]) - (a[0] * a[6] * a[9]) - (a[4] * a[1] * a[10]) + (a[4] * a[2] * a[9]) + (a[8] * a[1] * a[6]) - (a[8] * a[2] * a[5]);
        double det = (a[0] * inv[0]) + (a[1] * inv[4]) + (a[2] * inv[8]) + (a[3] * inv[12]);
        for (int i = 0; i < 16; i++) inv[i] /= det;
        return inv;
    }
}
