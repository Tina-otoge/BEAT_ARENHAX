using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BeatArenhax.CustomAvatars;

internal partial class Program
{
    // Builds a small but complete GLB/VRM in memory: a hierarchical skeleton, one skinned quad and the
    // VRM humanoid extension. Exercises the GLB container, accessor decoding, the humanoid map and the
    // height measurement without shipping a binary fixture.
    private static void RunCustomAvatarModelSelfTest()
    {
        string folder = Path.Combine(Path.GetTempPath(), "beatarenhax-avatar-selftest-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try
        {
            string vrmPath = Path.Combine(folder, "synthetic.vrm");
            File.WriteAllBytes(vrmPath, SyntheticVrm.Build());
            List<CustomAvatarModel> models = CustomAvatarModel.ScanFolder(folder);
            if (models.Count != 1)
                throw new InvalidOperationException("Avatar scan self-test failed: found " + models.Count + " models."); CustomAvatarModel model = models[0];
            if (!model.IsValid) throw new InvalidOperationException("Synthetic VRM was rejected: " + model.Error);
            if (model.DisplayName != "Selftest Avatar")
                throw new InvalidOperationException("VRM meta title was not used as the name: " + model.DisplayName);
            if (model.Id != "synthetic.vrm")
                throw new InvalidOperationException("Avatar id self-test failed: " + model.Id);
            if (Math.Abs(model.Height - SyntheticVrm.ExpectedHeight) > 0.02f)
                throw new InvalidOperationException($"Avatar height self-test failed: {model.Height:0.###}");
            foreach (HumanoidBone bone in HumanoidMap.Required)
                if (!model.Bones.ContainsKey(bone))
                    throw new InvalidOperationException("VRM humanoid map self-test failed, missing " + bone);
            if (model.Document.Meshes.Count != 1 || model.Document.Meshes[0].Primitives.Count != 1)
                throw new InvalidOperationException("VRM mesh parsing self-test failed.");
            if (model.Document.Skins.Count != 1 || model.Document.Skins[0].Joints.Length != 22)
                throw new InvalidOperationException("VRM skin parsing self-test failed.");

            // Plain glTF names, no VRM extension: bones must still be found by name heuristic, and with
            // no title in the file the picker label falls back to the file name including its extension.
            string glbPath = Path.Combine(folder, "named.glb");
            File.WriteAllBytes(glbPath, SyntheticVrm.Build(withVrmExtension: false));
            CustomAvatarModel named = CustomAvatarModel.Load(folder, glbPath);
            if (!named.IsValid) throw new InvalidOperationException("glTF name heuristic was rejected: " + named.Error);
            if (!named.Bones.ContainsKey(HumanoidBone.LeftFoot) || !named.Bones.ContainsKey(HumanoidBone.RightHand))
                throw new InvalidOperationException("glTF bone name heuristic self-test failed.");
            if (named.DisplayName != "named.glb")
                throw new InvalidOperationException("File name fallback self-test failed: " + named.DisplayName);

            // VRM 1.0 keeps the model name in VRMC_vrm meta.name instead of VRM meta.title.
            byte[] vrm1 = SyntheticVrm.Build(withVrmExtension: false, vrm1Title: "Selftest VRM1 Avatar");
            string vrm1Path = Path.Combine(folder, "vrm1.vrm");
            File.WriteAllBytes(vrm1Path, vrm1);
            CustomAvatarModel vrmOne = CustomAvatarModel.Load(folder, vrm1Path);
            if (!vrmOne.IsValid) throw new InvalidOperationException("VRM 1.0 model was rejected: " + vrmOne.Error);
            if (vrmOne.DisplayName != "Selftest VRM1 Avatar")
                throw new InvalidOperationException("VRM 1.0 meta.name was not used as the name: " + vrmOne.DisplayName);

            // A model that cannot be posed must be reported, not loaded as a T-pose.
            string brokenPath = Path.Combine(folder, "broken.glb");
            File.WriteAllBytes(brokenPath, SyntheticVrm.Build(boneCount: 4));
            CustomAvatarModel broken = CustomAvatarModel.Load(folder, brokenPath);
            if (broken.IsValid || !broken.Error.Contains("missing bones"))
                throw new InvalidOperationException("Incomplete skeleton self-test failed: " + broken.Error);

            // Finger joints are resolved by name because exporter conventions differ, and because VRM
            // humanoid maps commonly list body bones only. A model without them must still load: fingers
            // are optional, its hands just stay rigid.
            if (model.Bones.Keys.Any(bone => bone >= HumanoidBone.LeftThumb1))
                throw new InvalidOperationException("Finger self-test failed: bones invented for a model without fingers.");
            string fingeredPath = Path.Combine(folder, "fingers.vrm");
            File.WriteAllBytes(fingeredPath, SyntheticVrm.Build(fingers: true));
            CustomAvatarModel fingered = CustomAvatarModel.Load(folder, fingeredPath);
            if (!fingered.IsValid) throw new InvalidOperationException("Fingered model was rejected: " + fingered.Error);
            foreach (HumanoidBone bone in Enum.GetValues<HumanoidBone>().Where(bone => bone >= HumanoidBone.LeftThumb1))
                if (!fingered.Bones.ContainsKey(bone))
                    throw new InvalidOperationException("Finger self-test failed, missing " + bone);
            RunHumanoidFingerNameSelfTest();

            // Unity rips and Blender rigs commonly carry four joints per finger, the last being the
            // fingertip. Only three slots exist per finger, so the extra joint has to fold onto the
            // distal one; mapping it as a fourth joint indexed past the end of the bone table and made
            // every such avatar throw while the rig was being built.
            string fourPath = Path.Combine(folder, "four-joint.vrm");
            File.WriteAllBytes(fourPath, SyntheticVrm.Build(fingers: true, fingerJoints: 4));
            CustomAvatarModel fourJoint = CustomAvatarModel.Load(folder, fourPath);
            if (!fourJoint.IsValid) throw new InvalidOperationException("Four-joint finger model was rejected: " + fourJoint.Error);
            int boneCount = Enum.GetValues<HumanoidBone>().Length;
            foreach ((HumanoidBone bone, _) in fourJoint.Bones)
                if ((int)bone < 0 || (int)bone >= boneCount)
                    throw new InvalidOperationException($"Four-joint finger self-test failed: {bone} ({(int)bone}) is outside 0..{boneCount - 1}.");
            if (fourJoint.Bones.Count != fingered.Bones.Count)
                throw new InvalidOperationException(
                    $"Four-joint finger self-test failed: {fourJoint.Bones.Count} bones mapped, expected {fingered.Bones.Count}.");
            foreach (HumanoidBone bone in Enum.GetValues<HumanoidBone>().Where(bone => bone >= HumanoidBone.LeftThumb1))
                if (!fourJoint.Bones.ContainsKey(bone))
                    throw new InvalidOperationException("Four-joint finger self-test failed, missing " + bone);

            // Junk files are skipped individually rather than failing the whole scan.
            File.WriteAllBytes(Path.Combine(folder, "junk.vrm"), [1, 2, 3, 4]);
            List<CustomAvatarModel> mixed = CustomAvatarModel.ScanFolder(folder);
            if (mixed.Count != 7 || mixed.Count(item => item.IsValid) != 5)
                throw new InvalidOperationException($"Mixed folder self-test failed: {mixed.Count} found, {mixed.Count(item => item.IsValid)} valid.");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    // Imports the synthetic FBX in both handedness conventions and checks that each comes out as the
    // same right-handed model: left arm and leg on +X, counter-clockwise front face looking down +Z,
    // helper geometry and colliders dropped, Unity material data applied.
    // Finger joints are matched by rule instead of by a name list, so the spellings used by the common
    // exporters are checked one by one. Each case also asserts that the hand itself still resolves to
    // the hand, since "LeftHandIndex1" contains "LeftHand".
    private static void RunHumanoidFingerNameSelfTest()
    {
        (string Name, HumanoidBone Bone)[] cases =
        [
            ("J_Bip_L_Thumb1", HumanoidBone.LeftThumb1),
            ("J_Bip_L_Index1", HumanoidBone.LeftIndex1),
            ("J_Bip_L_Middle2", HumanoidBone.LeftMiddle2),
            ("J_Bip_L_Ring3", HumanoidBone.LeftRing3),
            ("J_Bip_L_Little2", HumanoidBone.LeftPinky2),
            ("J_Bip_R_Little3", HumanoidBone.RightPinky3),
            ("LeftHandIndex1", HumanoidBone.LeftIndex1),
            ("LeftHandThumb2", HumanoidBone.LeftThumb2),
            ("RightHandPinky3", HumanoidBone.RightPinky3),
            ("mixamorig:LeftHandMiddle1", HumanoidBone.LeftMiddle1),
            ("mixamorig:RightHandRing2", HumanoidBone.RightRing2),
            ("LeftIndexProximal", HumanoidBone.LeftIndex1),
            ("LeftIndexIntermediate", HumanoidBone.LeftIndex2),
            ("LeftIndexDistal", HumanoidBone.LeftIndex3),
            ("RightLittleProximal", HumanoidBone.RightPinky1),
            ("RightThumbDistal", HumanoidBone.RightThumb3),
            ("Left_Hand_Ring_2", HumanoidBone.LeftRing2),
            // A fourth joint is the fingertip, which folds onto the distal slot instead of indexing past
            // the end of the bone table.
            ("LeftHandPinky4", HumanoidBone.LeftPinky3),
            ("RightHandThumb4", HumanoidBone.RightThumb3),
            ("RightHandPinky4", HumanoidBone.RightPinky3),
            ("LeftHandIndex4", HumanoidBone.LeftIndex3),
            ("LeftHand", HumanoidBone.LeftHand),
            ("RightHand", HumanoidBone.RightHand),
        ];
        foreach ((string name, HumanoidBone expected) in cases)
        {
            if (!HumanoidMap.NamesBone(name))
                throw new InvalidOperationException("Finger name self-test failed, not recognised: " + name);
            HumanoidBone actual = HumanoidMap.ResolveName(name); if (actual != expected)
                throw new InvalidOperationException($"Finger name self-test failed: '{name}' resolved to {actual}, expected {expected}.");
        }
        if (HumanoidMap.NamesBone("LeftHand_attach") || HumanoidMap.NamesBone("pinky_toe"))
            throw new InvalidOperationException("Finger name self-test failed: a non-finger bone was claimed.");
    }

    private static void RunCustomAvatarFbxSelfTest()
    {
        string folder = Path.Combine(Path.GetTempPath(), "beatarenhax-fbx-selftest-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(Path.Combine(folder, "Materials"));
        try
        {
            File.WriteAllBytes(Path.Combine(folder, SyntheticFbx.TextureName + ".png"), SyntheticVrm.TinyPng);
            File.WriteAllText(Path.Combine(folder, "Materials", SyntheticFbx.MaterialName + ".json"),
                """
                {"m_SavedProperties":{
                  "m_TexEnvs":[{"Key":"_MainTex","Value":{"m_Texture":{"Name":"skin_tex","IsNull":false}}}],
                  "m_Floats":[{"Key":"_AlphaMode","Value":1.0},{"Key":"_Cutoff","Value":0.3},{"Key":"_M_CullMode","Value":0.0}],
                  "m_Colors":[{"Key":"_Color","Value":{"r":0.5,"g":0.5,"b":0.5,"a":1.0}}]}}
                """);
            foreach (bool asciiFile in new[] { false, true })
                foreach (bool mirrored in new[] { false, true })
                {
                    string path = Path.Combine(folder, asciiFile ? "ascii.fbx" : "plain.fbx");
                    File.WriteAllBytes(path, SyntheticFbx.Build(mirrored, asciiFile));
                    CustomAvatarModel model = CustomAvatarModel.Load(folder, path);
                    string label = (mirrored ? "left-handed" : "right-handed") + (asciiFile ? " ASCII FBX" : " binary FBX");
                    if (!model.IsValid) throw new InvalidOperationException(label + " was rejected: " + model.Error);
                    GltfDocument doc = model.Document;
                    if (doc.Nodes.Any(node => node.Name.StartsWith("Magica", StringComparison.Ordinal)))
                        throw new InvalidOperationException(label + ": collider node was imported.");
                    if (doc.Meshes.Count != 1 || doc.Meshes[0].Primitives.Count != 1)
                        throw new InvalidOperationException(label + ": helper geometry was not skipped.");
                    if (Math.Abs(model.Height - SyntheticVrm.ExpectedHeight) > 0.02f)
                        throw new InvalidOperationException($"{label}: height {model.Height:0.###}");
                    foreach ((HumanoidBone left, HumanoidBone right) in new[]
                    {
                    (HumanoidBone.LeftUpperArm, HumanoidBone.RightUpperArm),
                    (HumanoidBone.LeftUpperLeg, HumanoidBone.RightUpperLeg),
                })
                        if (doc.Nodes[model.Bones[left]].Translation[0] <= 0 || doc.Nodes[model.Bones[right]].Translation[0] >= 0)
                            throw new InvalidOperationException($"{label}: {left} is not on +X.");

                    GltfDocument.Primitive primitive = doc.Meshes[0].Primitives[0];
                    float[] positions = doc.ReadFloats(primitive.Attributes["POSITION"], out int vertexCount);
                    int[] indices = doc.ReadIndices(primitive.Indices, out _);
                    if (vertexCount != 4 || indices.Length != 6)
                        throw new InvalidOperationException($"{label}: {vertexCount} vertices, {indices.Length} indices.");
                    float[] Vertex(int index)
                    {
                        return [positions[index * 3], positions[(index * 3) + 1], positions[(index * 3) + 2]];
                    }

                    float[] a = Vertex(indices[0]), b = Vertex(indices[1]), c = Vertex(indices[2]);
                    float normalZ = ((b[0] - a[0]) * (c[1] - a[1])) - ((b[1] - a[1]) * (c[0] - a[0]));
                    if (normalZ <= 0) throw new InvalidOperationException(label + ": front face is not counter-clockwise toward +Z.");
                    for (int i = 0; i < vertexCount; i++)
                        if (Math.Abs(Math.Abs(positions[i * 3]) - 0.2f) > 1e-4f || Math.Abs(positions[(i * 3) + 2]) > 1e-4f)
                            throw new InvalidOperationException(label + ": vertex position is wrong.");

                    float[] uv = doc.ReadFloats(primitive.Attributes["TEXCOORD_0"], out _);
                    for (int i = 0; i < vertexCount; i++)
                    {
                        float expectedU = positions[i * 3] > 0 ? 1f : 0f;
                        float expectedV = 1f - (positions[(i * 3) + 1] > 0 ? 1f : 0f);
                        if (Math.Abs(uv[i * 2] - expectedU) > 1e-4f || Math.Abs(uv[(i * 2) + 1] - expectedV) > 1e-4f)
                            throw new InvalidOperationException(label + ": UV does not follow the vertex.");
                    }

                    if (doc.Skins.Count != 1 || doc.Skins[0].Joints.Length != 2)
                        throw new InvalidOperationException(label + ": skin was not imported.");
                    float[] weights = doc.ReadFloats(primitive.Attributes["WEIGHTS_0"], out _);
                    for (int i = 0; i < vertexCount; i++)
                    {
                        bool upper = positions[(i * 3) + 1] > 1f;
                        float total = weights[i * 4] + weights[(i * 4) + 1] + weights[(i * 4) + 2] + weights[(i * 4) + 3];
                        if (Math.Abs(total - 1f) > 1e-4f) throw new InvalidOperationException(label + ": weights are not normalised.");
                        int influences = Enumerable.Range(0, 4).Count(k => weights[(i * 4) + k] > 0f);
                        if (influences != (upper ? 2 : 1)) throw new InvalidOperationException(label + ": wrong influence count.");
                    }

                    // Hips are at x = 0, so the inverse bind matrix is a pure translation by -(0, 0.9, 0).
                    float[] inverse = doc.Skins[0].InverseBindMatrices;
                    if (Math.Abs(inverse[13] + 0.9f) > 1e-4f) throw new InvalidOperationException(label + ": inverse bind matrix is wrong.");

                    GltfDocument.Material material = doc.Materials[primitive.Material];
                    if (material.AlphaMode != "MASK" || Math.Abs(material.AlphaCutoff - 0.3f) > 1e-4f || !material.DoubleSided
                        || material.BaseColorImage < 0 || material.BaseColorFactor == null || Math.Abs(material.BaseColorFactor[0] - 0.5f) > 1e-4f)
                        throw new InvalidOperationException(label + ": Unity material data was not applied.");
                }
            // Junk is reported as an error, not a crash.
            string junk = Path.Combine(folder, "junk.fbx");
            File.WriteAllBytes(junk, [0x4B, 0x61, 0x79, 0x64, 0x61, 0x72, 0x61, 0x00, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15]);
            CustomAvatarModel rejected = CustomAvatarModel.Load(folder, junk);
            if (rejected.IsValid || rejected.Error == null) throw new InvalidOperationException("A corrupt FBX should be rejected.");

            // An ASCII file that is not FBX text, and a binary header without records.
            string notFbx = Path.Combine(folder, "notes.fbx");
            File.WriteAllText(notFbx, "; just a comment\nnot a node\n");
            if (CustomAvatarModel.Load(folder, notFbx).IsValid) throw new InvalidOperationException("Non-FBX text should be rejected.");

            // MMD skeletons name the thigh "leg" and the shin "knee"; the generic patterns would read
            // "leg_L" as Mixamo's shin. Check the mapping, not just that the file loads.
            string mmd = Path.Combine(folder, "mmd.fbx");
            File.WriteAllBytes(mmd, SyntheticFbx.Build(false, ascii: true, mmdNames: true));
            CustomAvatarModel mmdModel = CustomAvatarModel.Load(folder, mmd);
            if (!mmdModel.IsValid) throw new InvalidOperationException("MMD-named FBX was rejected: " + mmdModel.Error);
            foreach ((HumanoidBone bone, string expected) in new[]
            {
                (HumanoidBone.LeftUpperLeg, "leg_L"), (HumanoidBone.LeftLowerLeg, "knee_L"),
                (HumanoidBone.LeftFoot, "ankle_L"), (HumanoidBone.LeftUpperArm, "arm_L"),
                (HumanoidBone.LeftLowerArm, "elbow_L"), (HumanoidBone.LeftHand, "wrist_L"),
                (HumanoidBone.Hips, "waist"),
            })
                if (!string.Equals(mmdModel.Document.Nodes[mmdModel.Bones[bone]].Name, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"MMD bone {bone} mapped to '{mmdModel.Document.Nodes[mmdModel.Bones[bone]].Name}', expected '{expected}'.");

            // Unity rips type most skeleton bones "Null", so the leaf-Null filter used to drop hands and
            // feet; a decorative "cloth_waist" also used to flip the whole skeleton into MMD reading,
            // which loses the shin. Both are covered by the marker names below.
            foreach (bool asciiFile in new[] { false, true })
            {
                string rip = Path.Combine(folder, asciiFile ? "rip-ascii.fbx" : "rip.fbx");
                File.WriteAllBytes(rip, SyntheticFbx.BuildUnityRip(asciiFile));
                CustomAvatarModel ripModel = CustomAvatarModel.Load(folder, rip);
                string label = asciiFile ? "Unity-rip ASCII FBX" : "Unity-rip binary FBX";
                if (!ripModel.IsValid) throw new InvalidOperationException(label + " was rejected: " + ripModel.Error);
                GltfDocument ripDoc = ripModel.Document;
                foreach ((HumanoidBone bone, string expected) in new[]
                {
                    (HumanoidBone.Hips, "Hips"), (HumanoidBone.Spine, "Spine"), (HumanoidBone.Chest, "Spine1"),
                    (HumanoidBone.LeftUpperArm, "L_Arm"), (HumanoidBone.LeftLowerArm, "L_ForeArm"),
                    (HumanoidBone.LeftHand, "L_Hand"), (HumanoidBone.RightHand, "R_Hand"),
                    (HumanoidBone.LeftUpperLeg, "L_UpLeg"), (HumanoidBone.LeftLowerLeg, "L_Leg"),
                    (HumanoidBone.LeftFoot, "L_Foot"), (HumanoidBone.RightFoot, "R_Foot"),
                })
                    if (!ripModel.Bones.TryGetValue(bone, out int node)
                        || !string.Equals(ripDoc.Nodes[node].Name, expected, StringComparison.Ordinal))
                        throw new InvalidOperationException($"{label}: {bone} mapped to '" +
                            (ripModel.Bones.TryGetValue(bone, out int mapped) ? ripDoc.Nodes[mapped].Name : "<none>") +
                            $"', expected '{expected}'.");
                // The untextured outline hull must be gone, while the real skinned body remains. The node
                // itself stays in the hierarchy (it is a real transform) but must carry no mesh.
                if (ripDoc.Nodes.Any(node => node.Mesh >= 0 && node.Name.Contains("_line", StringComparison.Ordinal)))
                    throw new InvalidOperationException(label + ": the outline hull was imported.");
                if (!ripDoc.Nodes.Any(node => node.Name == "Body" && node.Mesh >= 0))
                    throw new InvalidOperationException(label + ": the body mesh is missing.");
                // The collider and decorative bones are not skeleton bones.
                foreach (string decoy in new[] { "Magica Capsule Collider (LeftLeg)", "cloth_waist" })
                    if (ripDoc.Nodes.Any(node => node.Name == decoy))
                        throw new InvalidOperationException($"{label}: '{decoy}' was imported as a bone.");
                if (Math.Abs(ripModel.Height - SyntheticVrm.ExpectedHeight) > 0.02f)
                    throw new InvalidOperationException($"{label}: height {ripModel.Height:0.###}");

                // A material with no base texture must be drawn with its own colour, not defaulted to
                // white: the untextured hair decal is black in the game's data.
                GltfDocument.Node decalNode = ripDoc.Nodes.FirstOrDefault(n => n.Name == "hair_angelring");
                if (decalNode == null || decalNode.Mesh < 0)
                    throw new InvalidOperationException(label + ": the decal mesh is missing.");
                int decalMaterial = ripDoc.Meshes[decalNode.Mesh].Primitives[0].Material;
                if (decalMaterial < 0) throw new InvalidOperationException(label + ": the decal has no material.");
                GltfDocument.Material decal = ripDoc.Materials[decalMaterial];
                if (decal.BaseColorImage >= 0)
                    throw new InvalidOperationException(label + ": the untextured decal picked up a texture.");
                if (decal.BaseColorFactor == null || decal.BaseColorFactor[0] > 0.01f || decal.BaseColorFactor[1] > 0.01f
                    || decal.BaseColorFactor[2] > 0.01f)
                    throw new InvalidOperationException(label + ": the untextured decal was not given its FBX colour.");
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    // Head aim: the turn must reproduce the camera's look direction at every heading, never roll the
    // head, and stay continuous where a single minimal-arc rotation collapsed. See AvatarHeadTurn.
    private static void RunCustomAvatarHeadTurnSelfTest()
    {
        AvatarHeadTurn.Axis restLook = new(0f, 0f, 1f);
        AvatarHeadTurn.Axis restSide = AvatarHeadTurn.Axis.Cross(AvatarHeadTurn.Axis.Up, restLook).Normalized;

        // Reproduces the camera direction for a whole sweep of headings and nods, with no roll: the
        // head's right axis must stay horizontal.
        float worst = 0f;
        for (int yaw = -180; yaw <= 180; yaw += 3)
            for (int pitch = -70; pitch <= 70; pitch += 5)
            {
                AvatarHeadTurn.Axis camera = Look(yaw, pitch, restLook);
                float state = 0f;
                AvatarHeadTurn.Solve(restLook, restSide, camera, ref state, out float headPitch, out AvatarHeadTurn.Axis axis);
                AvatarHeadTurn.Axis head = AvatarHeadTurn.Rotate(
                    AvatarHeadTurn.Rotate(restLook, state, AvatarHeadTurn.Axis.Up), headPitch, axis);
                worst = Math.Max(worst, AvatarHeadTurn.Axis.Subtract(head, camera).SqrMagnitude);
                AvatarHeadTurn.Axis right = AvatarHeadTurn.Rotate(
                    AvatarHeadTurn.Rotate(AvatarHeadTurn.Axis.Right, state, AvatarHeadTurn.Axis.Up), headPitch, axis);
                if (Math.Abs(right.Y) > 0.0005f)
                    throw new InvalidOperationException($"Head aim rolled {right.Y:0.####} at yaw {yaw}, pitch {pitch}.");
            }
        if (worst > 0.000001f)
            throw new InvalidOperationException($"Head aim missed the camera direction by {Math.Sqrt(worst):0.####}.");

        // A tiny nod about half a circle from the captured heading: the old minimal-arc turn collapsed
        // there, so the smallest nod slanted the arc and rolled the head right over. Yaw must stay put
        // and the head must stay upright.
        foreach (float nod in new[] { -0.05f, -0.01f, 0.01f, 0.05f })
        {
            AvatarHeadTurn.Axis camera = Look(180f, nod, restLook);
            float state = 0f;
            AvatarHeadTurn.Solve(restLook, restSide, camera, ref state, out float headPitch, out AvatarHeadTurn.Axis axis);
            if (Math.Abs(Math.Abs(state) - 180f) > 0.01f)
                throw new InvalidOperationException($"A {nod} degree nod at a half turn moved the yaw to {state}.");
            AvatarHeadTurn.Axis right = AvatarHeadTurn.Rotate(
                AvatarHeadTurn.Rotate(AvatarHeadTurn.Axis.Right, state, AvatarHeadTurn.Axis.Up), headPitch, axis);
            if (Math.Abs(right.Y) > 0.0005f)
                throw new InvalidOperationException($"A {nod} degree nod at a half turn rolled the head by {right.Y:0.####}.");
        }

        // Looking straight up has no heading. The previous yaw is kept instead of spinning the head.
        float straightUpYaw = 73f;
        AvatarHeadTurn.Solve(restLook, restSide, new AvatarHeadTurn.Axis(0f, 1f, 0f),
            ref straightUpYaw, out float upPitch, out _);
        if (straightUpYaw != 73f || Math.Abs(upPitch) > 90.5f)
            throw new InvalidOperationException($"Looking straight up changed yaw to {straightUpYaw} and pitch to {upPitch}.");

        Console.WriteLine("Custom avatar head aim self-test passed");
    }

    // Arm stretch: past the model's reach the upper arm must lengthen so the forearm can follow the
    // controller, the way the game's VRIK does for the vanilla avatar. The values come from the
    // stretch curve authored on the game's VRIK prefabs; see AvatarArmStretch.
    private static void RunCustomAvatarArmStretchSelfTest()
    {
        // Nothing stretches while the hand is within 90% of the model's reach: relaxed and mid-range
        // arm poses must keep the exact arm length they were authored with.
        foreach (float factor in new[] { 0f, 0.25f, 0.5f, 0.7f, 0.8999f })
            if (AvatarArmStretch.Evaluate(factor) != 0f)
                throw new InvalidOperationException($"Arm stretched by {AvatarArmStretch.Evaluate(factor)} at {factor} of reach.");

        // The curve's own keys, and constant extrapolation beyond them.
        foreach ((float factor, float expected) in new[] { (0.9f, 0f), (1f, 0.05f), (1.3f, 0.3f), (2f, 0.3f) })
        {
            float actual = AvatarArmStretch.Evaluate(factor);
            if (Math.Abs(actual - expected) > 0.005f)
                throw new InvalidOperationException($"Arm stretch at {factor} of reach was {actual:0.####}, expected {expected:0.####}.");
        }

        // Monotonic and never beyond the authored maximum: a wiggle would make the arm pump in and out.
        float previous = 0f;
        for (float factor = 0.85f; factor <= 1.5f; factor += 0.005f)
        {
            float stretch = AvatarArmStretch.Evaluate(factor);
            if (stretch < previous - 1e-6f)
                throw new InvalidOperationException($"Arm stretch fell from {previous:0.####} to {stretch:0.####} at {factor} of reach.");
            if (stretch > AvatarArmStretch.AuthoredMax + 1e-6f)
                throw new InvalidOperationException($"Arm stretch {stretch:0.####} exceeded the authored maximum.");
            previous = stretch;
        }

        // Stretching lengthens both segments by the same factor, so the arm now reaches (1 + m) times
        // its own length: that is what keeps the forearm on the controller instead of stopping short.
        // Below 90% of reach it must not change at all (the elbow simply bends), and the vanilla curve
        // tops out at 1.3x.
        const float upper = 0.30f;
        const float lower = 0.28f;
        float armLength = upper + lower;
        foreach (float want in new[] { 0.3f, 0.5f, 0.52f, 0.6f, 0.7f, 0.754f, 0.9f, 1.2f })
        {
            float stretch = AvatarArmStretch.Evaluate(want / armLength);
            float reach = armLength * (1f + stretch);
            if (want <= armLength * 0.9f && stretch != 0f)
                throw new InvalidOperationException($"A relaxed arm reaching for {want:0.###} m was stretched by {stretch:0.####}.");
            // Up to 1.3 arm lengths the stretched arm keeps up with the controller...
            if (want > armLength * 0.9f && want <= armLength * 1.3f && reach + 1e-5f < want)
                throw new InvalidOperationException($"An arm reaching for {want:0.###} m only got to {reach:0.###} m.");
            // ...and past that it stops at the authored maximum rather than stretching without end.
            if (reach > (armLength * (1f + AvatarArmStretch.AuthoredMax)) + 1e-5f)
                throw new InvalidOperationException($"An arm reaching for {want:0.###} m stretched to {reach:0.###} m.");
        }
        // The clamp is only a guard against a rig whose own curve is out of range.
        if (AvatarArmStretch.Clamp(-1f) != 0f || AvatarArmStretch.Clamp(5f) != AvatarArmStretch.Limit
            || AvatarArmStretch.Clamp(float.NaN) != 0f)
            throw new InvalidOperationException("Arm stretch clamping let an unusable value through.");

        // Short custom limbs must reach the same tracked position as ordinary limbs.
        foreach (float length in new[] { 0.24f, 0.4f, 0.58f, 0.75f })
        {
            foreach (float distance in new[] { 0.15f, 0.4f, 0.8f, 1.2f })
            {
                float authored = AvatarArmStretch.Evaluate(distance / length);
                foreach (float weight in new[] { 0f, 0.5f, 1f })
                {
                    float scale = AvatarArmStretch.ScaleForReach(distance, length, authored * weight);
                    float reach = (length * scale) - AvatarArmStretch.BendMargin;
                    if (reach + 1e-5f < distance)
                        throw new InvalidOperationException($"A {length} m arm stops at {reach} m for a {distance} m target.");
                    if (distance + AvatarArmStretch.BendMargin <= length && Math.Abs(scale - (1f + (authored * weight))) > 1e-5f)
                        throw new InvalidOperationException("A reachable target changed the authored arm stretch.");
                }
            }
        }

        Console.WriteLine("Custom avatar arm stretch self-test passed");
    }

    // Elbow pole: a relaxed arm's elbow must lean outwards, downwards and backwards on both sides.
    // The bug this guards against is asymmetric - the left arm was right and the right one bent
    // inwards and in front of the torso - which is invisible to "the arm is solved at all" checks
    // and very visible in VR.
    private static void RunCustomAvatarArmPoleSelfTest()
    {
        // A model facing +Z with world up: its own right is +X. The shoulder line runs from the
        // shoulder being solved to the other one, so it points to the model's left on the right arm.
        const float upper = 0.30f, lower = 0.28f;
        AvatarHeadTurn.Axis leftShoulder = new(-0.20f, 1.30f, 0f);
        AvatarHeadTurn.Axis rightShoulder = new(0.20f, 1.30f, 0f);
        AvatarHeadTurn.Axis acrossFromLeft = AvatarHeadTurn.Axis.Subtract(rightShoulder, leftShoulder);
        AvatarHeadTurn.Axis acrossFromRight = AvatarHeadTurn.Axis.Subtract(leftShoulder, rightShoulder);

        // A controller held low and a little in front, which is where a standing player's hands are.
        AvatarHeadTurn.Axis leftTarget = new(-0.20f, 0.98f, 0.32f);
        AvatarHeadTurn.Axis rightTarget = new(0.20f, 0.98f, 0.32f);

        // The elbow offset from the shoulder, plus the wrist, for one arm.
        static (AvatarHeadTurn.Axis Elbow, AvatarHeadTurn.Axis Wrist) Solve(
            AvatarHeadTurn.Axis shoulder, AvatarHeadTurn.Axis across, AvatarHeadTurn.Axis target, bool left)
        {
            AvatarHeadTurn.Axis offset = AvatarHeadTurn.Axis.Subtract(target, shoulder);
            float distance = (float)Math.Sqrt(offset.SqrMagnitude);
            float reach = Math.Min(distance, upper + lower - 0.005f);
            AvatarHeadTurn.Axis towards = offset.Normalized;
            string side = left ? "left" : "right";
            if (!AvatarArmPole.ElbowDirection(towards.X, towards.Y, towards.Z, reach, upper, lower,
                across.X, across.Y, across.Z, left, out float x, out float y, out float z))
                throw new InvalidOperationException($"No elbow direction for the {side} arm.");
            AvatarHeadTurn.Axis direction = new(x, y, z);
            if (Math.Abs(direction.SqrMagnitude - 1f) > 1e-4f)
                throw new InvalidOperationException($"The {side} elbow direction was not a unit vector.");
            // The solve only chooses the bend direction: the elbow must still sit at the upper arm's
            // length and reach the wrist exactly, or the chain would miss the controller.
            float wristDistance = (float)Math.Sqrt(AvatarHeadTurn.Axis.Subtract(
                AvatarHeadTurn.Axis.Scale(towards, reach), AvatarHeadTurn.Axis.Scale(direction, upper)).SqrMagnitude);
            return Math.Abs(wristDistance - lower) > 1e-3f
                ? throw new InvalidOperationException(
                    $"The {side} forearm came out {wristDistance:0.####} m long instead of {lower:0.####} m.")
                : ((AvatarHeadTurn.Axis Elbow, AvatarHeadTurn.Axis Wrist))(AvatarHeadTurn.Axis.Scale(direction, upper), AvatarHeadTurn.Axis.Scale(towards, reach));
        }

        (AvatarHeadTurn.Axis leftElbow, _) = Solve(leftShoulder, acrossFromLeft, leftTarget, left: true);
        (AvatarHeadTurn.Axis rightElbow, _) = Solve(rightShoulder, acrossFromRight, rightTarget, left: false);

        // Outwards on both sides: the left elbow to the model's left, the right to its right. The bug
        // put the right elbow on the negative side, i.e. across the chest.
        AvatarHeadTurn.Axis bodyRight = new(1f, 0f, 0f);
        float leftOut = AvatarHeadTurn.Axis.Dot(leftElbow, bodyRight);
        float rightOut = AvatarHeadTurn.Axis.Dot(rightElbow, bodyRight);
        if (leftOut > -0.02f)
            throw new InvalidOperationException(
                $"The left elbow leaned {leftOut:0.###} towards the model's right instead of outwards.");
        if (rightOut < 0.02f)
            throw new InvalidOperationException(
                $"The right elbow leaned {rightOut:0.###} towards the model's left instead of outwards.");
        // The two arms are mirror images, so the lean has to be the same size on both.
        if (Math.Abs(Math.Abs(leftOut) - Math.Abs(rightOut)) > 1e-3f)
            throw new InvalidOperationException("The two elbows lean outwards by different amounts.");

        // Downward and never in front of the torso, on both sides.
        foreach ((string side, AvatarHeadTurn.Axis elbow) in
            new (string Side, AvatarHeadTurn.Axis Elbow)[] { ("left", leftElbow), ("right", rightElbow) })
        {
            if (AvatarHeadTurn.Axis.Dot(elbow, AvatarHeadTurn.Axis.Up) > -0.05f)
                throw new InvalidOperationException($"The {side} elbow did not hang below its shoulder.");
            if (AvatarHeadTurn.Axis.Dot(elbow, new AvatarHeadTurn.Axis(0f, 0f, 1f)) > 0.20f)
                throw new InvalidOperationException($"The {side} elbow stuck out in front of the torso.");
        }

        // Turned about, the elbows must keep leaning the same way relative to the body, which is what
        // reading the side from the shoulder line rather than from world axes buys.
        foreach (float yaw in new[] { 37f, 120f, -95f })
        {
            AvatarHeadTurn.Axis Turn(AvatarHeadTurn.Axis value)
            {
                return AvatarHeadTurn.Rotate(value, yaw, AvatarHeadTurn.Axis.Up);
            }

            AvatarHeadTurn.Axis shoulder = Turn(rightShoulder);
            AvatarHeadTurn.Axis across = Turn(acrossFromRight);
            AvatarHeadTurn.Axis target = Turn(rightTarget);
            AvatarHeadTurn.Axis towards = AvatarHeadTurn.Axis.Subtract(target, shoulder).Normalized;
            float reach = Math.Min((float)Math.Sqrt(AvatarHeadTurn.Axis.Subtract(target, shoulder).SqrMagnitude),
                upper + lower - 0.005f);
            if (!AvatarArmPole.ElbowDirection(towards.X, towards.Y, towards.Z, reach, upper, lower,
                across.X, across.Y, across.Z, left: false, out float x, out float y, out float z))
                throw new InvalidOperationException($"No elbow direction for the right arm yawed {yaw} degrees.");
            AvatarHeadTurn.Axis elbow = new(x, y, z);
            AvatarArmPole.BodyRight(across.X, across.Y, across.Z, left: false, out float rx, out float ry, out float rz);
            float outward = AvatarHeadTurn.Axis.Dot(elbow, new AvatarHeadTurn.Axis(rx, ry, rz));
            if (outward < 0.02f)
                throw new InvalidOperationException(
                    $"The right elbow leaned {outward:0.###} inwards on a rig yawed {yaw} degrees.");
            if (AvatarHeadTurn.Axis.Dot(elbow, AvatarHeadTurn.Axis.Up) > -0.05f)
                throw new InvalidOperationException($"The right elbow rose on a rig yawed {yaw} degrees.");
        }

        // A degenerate shoulder line has no "right" to read, so the usual rig's +X is used; the arm must
        // still bend outwards rather than give up or bend inwards.
        if (!AvatarArmPole.ElbowDirection(0.3f, -0.5f, 0.3f, 0.5f, upper, lower, 0f, 0f, 0f, left: false,
            out float dx, out float dy, out float dz))
            throw new InvalidOperationException("A degenerate shoulder line produced no elbow direction.");
        AvatarArmPole.BodyRight(0f, 0f, 0f, left: false, out float fx, out float fy, out float fz);
        if ((fx != 1f) || (fy != 0f) || (fz != 0f))
            throw new InvalidOperationException("A degenerate shoulder line did not fall back to the rig's +X.");
        if (AvatarHeadTurn.Axis.Dot(new AvatarHeadTurn.Axis(dx, dy, dz), new AvatarHeadTurn.Axis(fx, fy, fz)) < 0f)
            throw new InvalidOperationException("A degenerate shoulder line bent the arm inwards.");

        // A pole parallel to the arm (the hand straight out to the side at shoulder height) leaves no
        // axis to bend about; the fallback must still produce a usable direction.
        if (!AvatarArmPole.ElbowDirection(1f, 0f, 0f, upper + lower - 0.005f, upper, lower,
            acrossFromRight.X, acrossFromRight.Y, acrossFromRight.Z, left: false,
            out float sx, out float sy, out float sz))
            throw new InvalidOperationException("A pole parallel to the arm produced no elbow direction.");
        if (Math.Abs((sx * sx) + (sy * sy) + (sz * sz) - 1f) > 1e-4f)
            throw new InvalidOperationException("The fallback elbow direction was not a unit vector.");

        Console.WriteLine("Custom avatar arm pole self-test passed");
    }


    // Arm twist: the roll the hand asks for, which the arm's own swing does not provide, has to be shared
    // out instead of dumped in one joint. All in the forearm unwound the wrist but gathered the creases at
    // the elbow; the game ships RootMotion's TwistRelaxer for the same problem. So half turns the upper arm
    // and half twists the forearm, and the two halves must add back up to the whole discrepancy the hand
    // asked for - otherwise the wrist has to absorb the remainder.
    private static void RunCustomAvatarForearmTwistSelfTest()
    {
        // A resting forearm pointing down, with the hand hanging off it along the same direction.
        (float X, float Y, float Z, float W) restLower = Rotation(0.1f, 0.2f, -0.15f);
        AvatarHeadTurn.Axis down = new(0f, -1f, 0f);
        (float X, float Y, float Z, float W) restHand = QMul(restLower, Rotation(0.2f, -0.1f, 0.3f));

        // 1. When the controller's hand is exactly what the swing would produce, there is nothing to share
        //    out. That is the common case: the wrist is not asked to do anything the forearm does not
        //    already do.
        foreach (float yaw in new[] { 0f, 25f, 140f, -95f })
        {
            AvatarHeadTurn.Axis direction = AvatarHeadTurn.Rotate(down, yaw, new AvatarHeadTurn.Axis(0.3f, 0f, -0.7f)).Normalized;
            (float X, float Y, float Z, float W) swing = Swing(down, direction);
            (float X, float Y, float Z, float W) = QMul(swing, restHand);
            float twist = AvatarForearmTwist.Degrees(
                down.X, down.Y, down.Z, direction.X, direction.Y, direction.Z,
                restHand.X, restHand.Y, restHand.Z, restHand.W,
                X, Y, Z, W);
            if (Math.Abs(twist) > 0.01f)
                throw new InvalidOperationException(
                    $"An arm that already matches its hand was twisted by {twist:0.###} degrees.");
        }

        // 2. When the hand asks for a pure twist about the forearm, the measured discrepancy is exactly
        //    that, for any angle and any arm direction, so the two halves recover it exactly. The
        //    directions include one exactly opposite the rest - the hardest case, where the swing's axis is
        //    arbitrary.
        AvatarHeadTurn.Axis flip = new(0f, 1f, 0f);
        foreach ((AvatarHeadTurn.Axis direction, string which) in new (AvatarHeadTurn.Axis, string)[]
        {
            (down, "straight down"),
            (AvatarHeadTurn.Rotate(down, 63f, new AvatarHeadTurn.Axis(0.4f, 0f, -0.5f)).Normalized, "yawed 63"),
            (flip, "exactly reversed"),
            (AvatarHeadTurn.Rotate(down, -140f, new AvatarHeadTurn.Axis(0.4f, 0f, -0.5f)).Normalized, "yawed -140"),
        })
        {
            (float X, float Y, float Z, float W) swing = Swing(down, direction);
            foreach (float wanted in new[] { 5f, 37f, 90f, 175f, -60f, -170f })
            {
                (float X, float Y, float Z, float W) = QMul(AxisAngle(wanted, direction.X, direction.Y, direction.Z), QMul(swing, restHand));
                float twist = AvatarForearmTwist.Degrees(
                    down.X, down.Y, down.Z, direction.X, direction.Y, direction.Z,
                    restHand.X, restHand.Y, restHand.Z, restHand.W,
                    X, Y, Z, W);
                // Compare as angles, so a 360-degree multiple reads as zero.
                float difference = Math.Abs(((((twist - wanted) % 360f) + 540f) % 360f) - 180f);
                if (difference > 0.05f)
                    throw new InvalidOperationException(
                        $"A {wanted:0.#}-degree forearm twist was measured as {twist:0.###} degrees"
                        + $" with the forearm {which}.");
            }
        }

        // 3. A degenerate input must not produce a NaN, which would corrupt the arm for every later frame.
        foreach (float[] axes in new[] { new float[3], [float.NaN, 0f, 0f] })
        {
            float twist = AvatarForearmTwist.Degrees(
                down.X, down.Y, down.Z, axes[0], axes[1], axes[2],
                restHand.X, restHand.Y, restHand.Z, restHand.W,
                restHand.X, restHand.Y, restHand.Z, restHand.W);
            if (float.IsNaN(twist) || float.IsInfinity(twist))
                throw new InvalidOperationException("A degenerate forearm direction produced a NaN twist.");
        }

        Console.WriteLine("Custom avatar forearm twist self-test passed");
    }

    // A unit quaternion from a small rotation vector (axis * angle) with w = 1, normalised: the test
    // fixtures need rotations that are not multiples of 90 degrees, and every quaternion they build has
    // to be a real rotation or the twist maths is measuring nothing.
    private static (float X, float Y, float Z, float W) Rotation(float x, float y, float z)
    {
        float w = 1f;
        float length = (float)Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        return (x / length, y / length, z / length, w / length);
    }

    // The shortest-arc rotation from one direction to another, taken from the production code so the test
    // fixtures and the solver cannot disagree about a half turn.
    private static (float X, float Y, float Z, float W) Swing(AvatarHeadTurn.Axis from, AvatarHeadTurn.Axis to)
    {
        AvatarForearmTwist.Swing(from.X, from.Y, from.Z, to.X, to.Y, to.Z,
            out float x, out float y, out float z, out float w);
        return (x, y, z, w);
    }

    // Finger folds: the game's own hand bends must land on a custom rig as the same bend, about the
    // custom rig's own axes. The failure this guards against is subtle - copying the source joint's
    // rotation, or applying the bend on the wrong side, still looks like "fingers moving", but curls
    // them sideways or backwards through the palm.
    private static void RunCustomAvatarFingerFoldSelfTest()
    {
        // The bend is measured from the source's two local rotations, and must come out as the angle the
        // game actually turned the joint through, whatever axes that joint happens to use.
        (float X, float Y, float Z, float W) open = (0f, 0f, 0f, 1f);
        foreach (float degrees in new[] { 1f, 15f, 50f, 90f, 135f, 179f })
        {
            (float X, float Y, float Z, float W) = AxisAngle(degrees, 0.3f, 0.5f, 0.8f);
            float measured = AvatarFingerFold.BendDegrees(open.X, open.Y, open.Z, open.W,
                X, Y, Z, W);
            if (Math.Abs(measured - degrees) > 0.01f)
                throw new InvalidOperationException(
                    $"Finger fold self-test failed: {degrees} degree bend read back as {measured:0.###}.");
        }

        // A joint that has not moved must report no bend at all, so an open hand leaves the custom
        // fingers exactly where the model was authored.
        (float X, float Y, float Z, float W) strayRest = AxisAngle(41f, 0.2f, -0.9f, 0.4f);
        if (AvatarFingerFold.BendDegrees(strayRest.X, strayRest.Y, strayRest.Z, strayRest.W,
                strayRest.X, strayRest.Y, strayRest.Z, strayRest.W) > 0.0001f)
            throw new InvalidOperationException("Finger fold self-test failed: an open hand reported a bend.");

        // The bend must be independent of the joint's own rest orientation: the same turn from two
        // differently-rolled rests reads the same, which is what lets one rig's convention drive another.
        (float X, float Y, float Z, float W) rolled = AxisAngle(72f, 0f, 0f, 1f);
        (float X, float Y, float Z, float W) rolledNow = QMul(rolled, AxisAngle(50f, 0f, 1f, 0f));
        float fromRolled = AvatarFingerFold.BendDegrees(rolled.X, rolled.Y, rolled.Z, rolled.W,
            rolledNow.X, rolledNow.Y, rolledNow.Z, rolledNow.W);
        if (Math.Abs(fromRolled - 50f) > 0.01f)
            throw new InvalidOperationException(
                $"Finger fold self-test failed: a rolled rest gave {fromRolled:0.###} instead of 50.");

        // CurlAxis must be perpendicular to the finger, so a bend about it cannot twist the segment.
        foreach (float roll in new[] { 0f, 15f, 37f, 90f, 210f })
        {
            float radians = roll * (float)(Math.PI / 180.0);
            float ny = (float)Math.Cos(radians), nz = (float)Math.Sin(radians);
            AvatarFingerFold.CurlAxis(1f, 0f, 0f, 0f, ny, nz, 0f, 0f, 1f,
                out float ax, out float ay, out float az);
            if (Math.Abs(ax) > 0.0001f)
                throw new InvalidOperationException(
                    $"Finger fold self-test failed: a palm rolled {roll} degrees put {ax:0.###} of the curl axis "
                    + "along the finger, which would twist it.");
            if (Math.Abs((ay * ny) + (az * nz)) > 0.0001f)
                throw new InvalidOperationException(
                    $"Finger fold self-test failed: a palm rolled {roll} degrees left the curl axis out of the "
                    + "plane the finger moves in.");
        }

        // The hint only ever decides the sign, never the direction.
        AvatarFingerFold.CurlAxis(1f, 0f, 0f, 0f, 0.4f, 0.9f, 0f, 0f, 1f,
            out float px, out float py, out float pz);
        AvatarFingerFold.CurlAxis(1f, 0f, 0f, 0f, 0.4f, 0.9f, 0f, 0f, -1f,
            out float nx2, out float ny2, out float nz2);
        if (Math.Abs(px + nx2) > 0.0001f || Math.Abs(py + ny2) > 0.0001f || Math.Abs(pz + nz2) > 0.0001f)
            throw new InvalidOperationException("Finger fold self-test failed: the curl hint did not only flip the sign.");

        // A hand with no usable plane must not produce a NaN axis that would corrupt the whole chain.
        AvatarFingerFold.CurlAxis(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f,
            out float zx, out float zy, out float zz);
        if (float.IsNaN(zx) || float.IsNaN(zy) || float.IsNaN(zz))
            throw new InvalidOperationException("Finger fold self-test failed: a degenerate hand produced NaN.");

        // Applying a bend must leave an unbent joint exactly at its custom rest, and must not change the
        // size of the turn it was given.
        (float X, float Y, float Z, float W) customRest = AxisAngle(28f, 0f, 0f, 1f);
        AvatarFingerFold.Apply(0f, 0f, 1f, 0f,
            customRest.X, customRest.Y, customRest.Z, customRest.W,
            out float ox, out float oy, out float oz, out float ow);
        if (QAngle((ox, oy, oz, ow), customRest) > 0.0001f)
            throw new InvalidOperationException("Finger fold self-test failed: a zero bend moved the custom finger.");

        foreach (float degrees in new[] { 1f, 15f, 50f, 90f, 135f, 179f })
        {
            AvatarFingerFold.Apply(0.3f, 0.5f, 0.8f, degrees,
                customRest.X, customRest.Y, customRest.Z, customRest.W,
                out float x, out float y, out float z, out float w);
            float actual = QAngle(QMul((x, y, z, w), QConjugate(customRest)), open);
            if (Math.Abs(actual - degrees) > 0.01f)
                throw new InvalidOperationException(
                    $"Finger fold self-test failed: {degrees} degree bend came out as {actual:0.###}.");
        }

        Console.WriteLine("Custom avatar finger fold self-test passed");
    }

    // A unit quaternion turning by an angle in degrees about an axis of any non-zero length.
    private static (float X, float Y, float Z, float W) AxisAngle(float degrees, float x, float y, float z)
    {
        float scale = (float)Math.Sqrt((x * x) + (y * y) + (z * z));
        if (scale < 1e-6f) return (0f, 0f, 0f, 1f);
        float radians = degrees * (float)(Math.PI / 180.0);
        float sin = (float)Math.Sin(radians * 0.5f) / scale;
        return (x * sin, y * sin, z * sin, (float)Math.Cos(radians * 0.5f));
    }

    // q1 * q2 in Unity's order.
    private static (float X, float Y, float Z, float W) QMul(
        (float X, float Y, float Z, float W) a, (float X, float Y, float Z, float W) b)
    {
        AvatarFingerFold.Multiply(a.X, a.Y, a.Z, a.W, b.X, b.Y, b.Z, b.W,
            out float x, out float y, out float z, out float w);
        return (x, y, z, w);
    }

    private static (float X, float Y, float Z, float W) QConjugate((float X, float Y, float Z, float W) q) =>
        (-q.X, -q.Y, -q.Z, q.W);

    // Rotates a direction by a quaternion. Returned as an (X, Y, Z, 0) tuple so it can be fed straight
    // to AxisAngle.
    private static (float X, float Y, float Z, float W) QRotate(
        (float X, float Y, float Z) v, (float X, float Y, float Z, float W) q)
    {
        AvatarFingerFold.Rotate(v.X, v.Y, v.Z, q.X, q.Y, q.Z, q.W,
            out float x, out float y, out float z);
        return (x, y, z, 0f);
    }

    // Angle between two rotations, in degrees. Same convention as Quaternion.Angle.
    private static float QAngle((float X, float Y, float Z, float W) a, (float X, float Y, float Z, float W) b)
    {
        float length = (float)Math.Sqrt((a.X * a.X) + (a.Y * a.Y) + (a.Z * a.Z) + (a.W * a.W))
            * (float)Math.Sqrt((b.X * b.X) + (b.Y * b.Y) + (b.Z * b.Z) + (b.W * b.W));
        if (length < 1e-6f) return 0f;
        float dot = (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z) + (a.W * b.W);
        return (float)(2.0 * Math.Acos(Math.Clamp(Math.Abs(dot) / length, 0.0, 1.0)) * (180.0 / Math.PI));
    }

    // Which camera is the player's eye is not a fact about the avatar, so it is answered from the eye
    // anchor the game tracks rather than from a volume fitted to the model's head. A chibi scaled so its
    // crown sits below a standing player's eyes (Polaris Chord's "DAIKAISHO ORUKA c4", crown ~1.7 m)
    // could never contain the eye, so its head only hid while the player crouched into it.
    // See AvatarEyeCamera.
    private static void RunCustomAvatarEyeCameraSelfTest()
    {
        static IntPtr Next()
        {
            return ++_eyeCameraAddress;
        }

        IntPtr eyeCamera = Next();    // the Camera on the tracked CenterEyeAnchor
        IntPtr eyeTransform = Next(); // the anchor's own Transform
        IntPtr tracking = Next();     // an ancestor Transform of the anchor
        IntPtr childTransform = Next();// a child Transform of the anchor, carrying its own camera
        IntPtr otherCamera = Next();  // any other camera
        IntPtr otherTransform = Next();
        IntPtr[] anchorChain = [eyeTransform, tracking];

        // Measured in game: the VR eye is the Camera component on the CenterEyeAnchor itself.
        if (!AvatarEyeCamera.IsEyeCamera(false, eyeCamera, eyeTransform, anchorChain, eyeCamera))
            throw new InvalidOperationException("The camera on the eye anchor was not recognised.");
        // A rig that puts the camera on a child of the anchor is recognised through the chain.
        if (!AvatarEyeCamera.IsEyeCamera(false, otherCamera, childTransform, [childTransform, eyeTransform, tracking], IntPtr.Zero))
            throw new InvalidOperationException("A camera on a child of the eye anchor was not recognised.");
        // ... but this is identity, not proximity: another camera keeps the complete model.
        if (AvatarEyeCamera.IsEyeCamera(false, otherCamera, otherTransform, anchorChain, eyeCamera))
            throw new InvalidOperationException("A different camera was taken for the eye.");
        // The spectator camera is never the eye, whatever it is attached to.
        if (AvatarEyeCamera.IsEyeCamera(true, eyeCamera, eyeTransform, anchorChain, eyeCamera))
            throw new InvalidOperationException("The spectator flag was ignored.");
        // Nothing to go on: draw the complete model rather than a headless one.
        if (AvatarEyeCamera.IsEyeCamera(false, IntPtr.Zero, eyeTransform, anchorChain, eyeCamera))
            throw new InvalidOperationException("A null camera was treated as the eye.");
        if (AvatarEyeCamera.IsEyeCamera(false, otherCamera, otherTransform, null, IntPtr.Zero))
            throw new InvalidOperationException("A missing anchor chain and camera was treated as the eye.");

        Console.WriteLine("Custom avatar eye camera self-test passed");
    }

    private static int _eyeCameraAddress = 4096;

    // Unity-ripped characters are split into parallel body, face and hair skeletons, so the model holds
    // three bones called "Head" and only one of them is the bone the animator drives. Every one of them
    // has to count as head - for the first-person hiding and for the pose driver, which turns them with
    // the driven one - or the face, eye and hair meshes are left behind. See
    // AvatarHeadSkeleton.IsParallelHead.
    private static void RunCustomAvatarHeadSkeletonSelfTest()
    {
        AvatarHeadTurn.Axis head = new(0.02f, 1.45f, -0.03f);
        const float tolerance = AvatarHeadSkeleton.Tolerance;

        // Another skeleton's head: same name, same point, and a real joint of one of the skins. This is
        // the case the shipped models hit.
        if (!AvatarHeadSkeleton.IsParallelHead("Head", head, true, "Head", head))
            throw new InvalidOperationException("A coincident head of a parallel skeleton was not recognised.");
        // Rounding a few tenths of a millimetre must still count.
        AvatarHeadTurn.Axis rounded = new(head.X + 0.0004f, head.Y - 0.0004f, head.Z + 0.0004f);
        if (!AvatarHeadSkeleton.IsParallelHead("Head", rounded, true, "Head", head))
            throw new InvalidOperationException("A head rounded within the tolerance was not recognised.");
        // A copy that is not quite at the same point still counts, within the stated tolerance. Shipped
        // models round transforms, and one puts its face head a few millimetres off in the file.
        AvatarHeadTurn.Axis nudged = new(head.X, head.Y + (tolerance * 0.5f), head.Z);
        if (!AvatarHeadSkeleton.IsParallelHead("Head", nudged, true, "Head", head))
            throw new InvalidOperationException("A parallel head within the tolerance was not recognised.");
        // Past the tolerance the head belongs to something else - the gap to a genuinely separate head
        // (a second character's, or the model's own skull edge) is far larger than that.
        AvatarHeadTurn.Axis beyond = new(head.X, head.Y + (tolerance * 1.5f), head.Z);
        if (AvatarHeadSkeleton.IsParallelHead("Head", beyond, true, "Head", head))
            throw new InvalidOperationException("A head past the tolerance was treated as the same bone.");

        // A prop that merely carries the name is refused even when it sits on the head: it is not a skin
        // joint, so no mesh follows it and nothing needs to be turned or hidden.
        if (AvatarHeadSkeleton.IsParallelHead("Head", head, false, "Head", head))
            throw new InvalidOperationException("A non-joint transform named Head was treated as a head.");

        // A different bone that merely shares the name - a prop, or a second head modelled elsewhere -
        // must not drag its own subtree into the head.
        foreach (float offset in new[] { 0.05f, 0.3f, -0.05f, 1f })
        {
            AvatarHeadTurn.Axis elsewhere = new(head.X + offset, head.Y, head.Z);
            if (AvatarHeadSkeleton.IsParallelHead("Head", elsewhere, true, "Head", head))
                throw new InvalidOperationException($"A 'Head' {offset} m away was treated as the same bone.");
            if (AvatarHeadSkeleton.IsParallelHead("Head", head, true, "Head", elsewhere) !=
                AvatarHeadSkeleton.IsParallelHead("Head", elsewhere, true, "Head", head))
                throw new InvalidOperationException("The parallel-head test is not symmetric.");
        }

        // Names are exact: "Head" and "head" are different bones, and neither may match each other's
        // absence of a name.
        if (AvatarHeadSkeleton.IsParallelHead("head", head, true, "Head", head))
            throw new InvalidOperationException("A differently cased bone name was treated as the head.");
        if (AvatarHeadSkeleton.IsParallelHead(null, head, true, "Head", head)
            || AvatarHeadSkeleton.IsParallelHead("Head", head, true, null, head))
            throw new InvalidOperationException("A missing name was treated as the head.");

        Console.WriteLine("Custom avatar head skeleton self-test passed");
    }

    // A Unity rip's face and hair heads have no parent in common with the body's head, so they are held
    // at a fixed offset from it. The offset must survive the head turning: the copy has to end up where
    // the driven head's own turn puts it, no matter how many frames it has been applied for.
    private static void RunCustomAvatarParallelHeadSelfTest()
    {
        AvatarHeadTurn.Axis headPosition = new(0.1f, 1.4f, -0.02f);
        // The driven head's rest orientation, deliberately not identity so a transposed rotation shows.
        (float X, float Y, float Z, float W) headRest = QUnit(0.3f, -0.5f, 0.2f);
        // A copy a few centimetres off with its own turn, as a rip's hair head can be.
        AvatarHeadTurn.Axis copyPosition = new(0.104f, 1.428f, -0.011f);
        (float X, float Y, float Z, float W) copyRest = QUnit(-0.1f, 0.2f, 0.6f);

        AvatarHeadSkeleton.Offset offset = AvatarHeadSkeleton.Capture(headPosition,
            headRest.X, headRest.Y, headRest.Z, headRest.W,
            copyPosition, copyRest.X, copyRest.Y, copyRest.Z, copyRest.W);

        // While the head is at its rest, the copy must come back exactly where it was measured.
        (AvatarHeadTurn.Axis Position, (float X, float Y, float Z, float W) Rotation) atRest = Place(headPosition, headRest, offset);
        if (AvatarHeadTurn.Axis.Subtract(atRest.Position, copyPosition).SqrMagnitude > 1e-10f)
            throw new InvalidOperationException("A parallel head moved while the driven head was at rest.");
        if (QAngle(atRest.Rotation, copyRest) > 0.01f)
            throw new InvalidOperationException($"A parallel head turned {QAngle(atRest.Rotation, copyRest):0.###} degrees at rest.");

        // Any turn of the driven head must carry the copy with it: the copy's offset from the head has to
        // turn by the same amount, and its own rotation has to gain that turn as well.
        foreach (float yaw in new[] { 15f, 90f, -140f })
        {
            (float X, float Y, float Z, float W) turn = AxisAngle(yaw, 0f, 1f, 0f);
            (float X, float Y, float Z, float W) turned = QMul(turn, headRest);
            (AvatarHeadTurn.Axis Position, (float X, float Y, float Z, float W) Rotation) placed = Place(headPosition, turned, offset);
            AvatarHeadTurn.Axis delta = AvatarHeadTurn.Axis.Subtract(copyPosition, headPosition);
            (float X, float Y, float Z, float W) = QRotate((delta.X, delta.Y, delta.Z), turn);
            AvatarHeadTurn.Axis expected = AvatarHeadTurn.Axis.Add(headPosition,
                new AvatarHeadTurn.Axis(X, Y, Z));
            float drift = (float)Math.Sqrt(AvatarHeadTurn.Axis.Subtract(placed.Position, expected).SqrMagnitude);
            if (drift > 1e-4f)
                throw new InvalidOperationException($"A parallel head drifted {drift:0.####} m at yaw {yaw}.");
            if (QAngle(placed.Rotation, QMul(turn, copyRest)) > 0.01f)
                throw new InvalidOperationException($"A parallel head turned {QAngle(placed.Rotation, QMul(turn, copyRest)):0.###} degrees wrong at yaw {yaw}.");
        }

        // Applying the same head pose again must not accumulate: the offset is fixed, not re-measured
        // from the frame it was last placed in.
        _ = Place(headPosition, headRest, offset);
        (AvatarHeadTurn.Axis Position, (float X, float Y, float Z, float W) Rotation) again = Place(headPosition, headRest, offset);
        if (AvatarHeadTurn.Axis.Subtract(again.Position, copyPosition).SqrMagnitude > 1e-10f)
            throw new InvalidOperationException("A parallel head drifted when the same pose was applied twice.");

        Console.WriteLine("Custom avatar parallel head self-test passed");
    }

    // A character rip can carry the hand bones and bind no vertices to them - Polaris Chord's
    // "DAIKAISHO ORUKA c4" is a costume layer authored without hands - so the model ends at the wrist and
    // the game's own hands have to be drawn over it (see VanillaArms). Whether a model draws a hand is
    // therefore measured from its skin weights, by AvatarHandGeometry.
    private static void RunCustomAvatarHandGeometrySelfTest()
    {
        // Two hands' worth of vertices: one joint per hand, in joint slots 0 and 1.
        bool[] bothHands = [true, true, true, true];
        int[] joints = [0, 0, 0, 0, 1, 1, 1, 1, 0, 0, 0, 0];
        float[] weights = [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f];
        int all = AvatarHandGeometry.Count(3, joints, weights, bothHands);
        if (all != 3)
            throw new InvalidOperationException($"{all} of 3 fully bound hand vertices were counted.");

        // A vertex only counts when most of it is on the hand: half the weight spread onto the forearm is
        // below the threshold, three quarters is not.
        float[] belowThreshold = [0.4f, 0.6f, 0f, 0f];
        int[] splitJoints = [0, 2, 2, 2];
        bool[] hand = [true, false, false, false];
        if (AvatarHandGeometry.Count(1, splitJoints, belowThreshold, hand) != 0)
            throw new InvalidOperationException("A vertex mostly bound to the forearm counted as a hand vertex.");
        float[] aboveThreshold = [0.6f, 0.4f, 0f, 0f];
        if (AvatarHandGeometry.Count(1, splitJoints, aboveThreshold, hand) != 1)
            throw new InvalidOperationException("A vertex mostly bound to the hand was not counted.");

        // Finger joints are handed in as part of the hand, since a model can bind its hand mesh to them.
        bool[] withFingers = [false, true, false, false];
        if (AvatarHandGeometry.Count(1, splitJoints, aboveThreshold, withFingers) != 0)
            throw new InvalidOperationException("A vertex on a joint that is not part of the hand was counted.");

        // A skeleton-only hand: the bones exist, nothing is bound to them. That is the case this feature
        // exists for, so no vertices must never be mistaken for a drawn hand.
        if (AvatarHandGeometry.HasHand(0))
            throw new InvalidOperationException("A hand with no vertices was reported as drawn.");
        // A few stray vertices are not a hand either.
        if (AvatarHandGeometry.HasHand(AvatarHandGeometry.MinimumVertices - 1))
            throw new InvalidOperationException("A hand below the vertex minimum was reported as drawn.");
        if (!AvatarHandGeometry.HasHand(AvatarHandGeometry.MinimumVertices))
            throw new InvalidOperationException("A hand at the vertex minimum was not reported as drawn.");
        // A missing mesh (no weights at all) is not a hand.
        if (AvatarHandGeometry.Count(4, null, null, bothHands) != 0)
            throw new InvalidOperationException("A mesh with no skin data reported hand vertices.");

        Console.WriteLine("Custom avatar hand geometry self-test passed");
    }

    // Applies a captured parallel-head offset to a head pose, in the same steps the driver uses.
    private static (AvatarHeadTurn.Axis Position, (float X, float Y, float Z, float W) Rotation) Place(
        AvatarHeadTurn.Axis headPosition, (float X, float Y, float Z, float W) head, AvatarHeadSkeleton.Offset offset)
    {
        AvatarHeadSkeleton.Apply(headPosition, head.X, head.Y, head.Z, head.W, offset,
            out AvatarHeadTurn.Axis position, out float x, out float y, out float z, out float w);
        return (position, (x, y, z, w));
    }

    // A normalised quaternion from an unnormalised rotation vector, so the tests use rotations that are
    // not multiples of 90 degrees.
    private static (float X, float Y, float Z, float W) QUnit(float x, float y, float z)
    {
        float w = 1f;
        float length = (float)Math.Sqrt((x * x) + (y * y) + (z * z) + (w * w));
        return (x / length, y / length, z / length, w / length);
    }

    // A camera look direction at a heading (yaw about up from the rest look) and a nod (pitch about the
    // camera's own right axis), like a headset that turns and then tips.
    private static AvatarHeadTurn.Axis Look(float yaw, float pitch, AvatarHeadTurn.Axis restLook)
    {
        AvatarHeadTurn.Axis yawed = AvatarHeadTurn.Rotate(restLook, yaw, AvatarHeadTurn.Axis.Up);
        AvatarHeadTurn.Axis right = AvatarHeadTurn.Axis.Cross(AvatarHeadTurn.Axis.Up, yawed).Normalized;
        return AvatarHeadTurn.Rotate(yawed, pitch, right);
    }

    // Portrait cache: the path mapping, the "never regenerate" rule and the boot-time pruning of images
    // whose model disappeared. Uses a real temp folder, like the model scan tests above.
    private static void RunCustomAvatarThumbnailCacheSelfTest()
    {
        string folder = Path.Combine(Path.GetTempPath(), "beatarenhax-thumbnail-selftest-" + Guid.NewGuid().ToString("N"));
        string cache = Path.Combine(folder, CustomAvatarThumbnailCache.FolderName);
        try
        {
            // The cache mirrors the avatar tree and keeps the whole avatar file name.
            string expected = Path.Combine(cache, "pack", "nested", "Model.vrm.jpg");
            if (!string.Equals(CustomAvatarThumbnailCache.PathFor(cache, "pack/nested/Model.vrm"), expected,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Thumbnail path does not mirror the avatar path.");
            // Ids and backslashes from Windows-only code paths resolve to the same file.
            if (!string.Equals(CustomAvatarThumbnailCache.PathFor(cache, @"pack\nested\Model.vrm"), expected,
                StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Backslash ids do not resolve to the same thumbnail.");
            foreach (string escaped in new[] { "../outside.vrm", "pack/../../outside.vrm", "./Model.vrm", "pack//Model.vrm", "" })
                if (CustomAvatarThumbnailCache.PathFor(cache, escaped) != null)
                    throw new InvalidOperationException("Thumbnail path accepted an invalid id: " + escaped);

            // Missing pictures read as empty, and writing one is picked up by Exists/Read.
            if (CustomAvatarThumbnailCache.Exists(cache, "pack/nested/Model.vrm")
                || CustomAvatarThumbnailCache.Read(cache, "pack/nested/Model.vrm") != null)
                throw new InvalidOperationException("A thumbnail that was never captured was reported as present.");
            int version = CustomAvatarThumbnailCache.Version;
            if (!CustomAvatarThumbnailCache.Write(cache, "pack/nested/Model.vrm", [1, 2, 3], out string error))
                throw new InvalidOperationException("Writing a thumbnail failed: " + error);
            if (CustomAvatarThumbnailCache.Version == version)
                throw new InvalidOperationException("Writing a thumbnail did not change the cache version.");
            byte[] read = CustomAvatarThumbnailCache.Read(cache, "pack/nested/Model.vrm");
            if (!CustomAvatarThumbnailCache.Exists(cache, "pack/nested/Model.vrm") || read == null || read.Length != 3)
                throw new InvalidOperationException("A written thumbnail could not be read back.");
            if (CustomAvatarThumbnailCache.Write(cache, "pack/nested/Model.vrm", [], out _))
                throw new InvalidOperationException("An empty thumbnail was accepted.");

            // A second model in another folder, and one whose folder disappears entirely.
            _ = CustomAvatarThumbnailCache.Write(cache, "pack/Other.glb", [4], out _);
            _ = CustomAvatarThumbnailCache.Write(cache, "gone/Gone.vrm", [5], out _);

            // Pruning keeps the pictures of models that still exist, deletes the orphans and cleans up the
            // folders that deletion left empty.
            List<string> errors = [];
            List<string> removed = CustomAvatarThumbnailCache.Prune(cache, ["pack/nested/Model.vrm"], errors);
            if (errors.Count != 0) throw new InvalidOperationException("Pruning reported errors: " + string.Join("; ", errors));
            if (removed.Count != 2 || !removed.Contains("pack/Other.glb.jpg") || !removed.Contains("gone/Gone.vrm.jpg"))
                throw new InvalidOperationException("Pruning removed [" + string.Join(", ", removed) + "].");
            if (!CustomAvatarThumbnailCache.Exists(cache, "pack/nested/Model.vrm"))
                throw new InvalidOperationException("Pruning deleted a thumbnail whose avatar still exists.");
            if (Directory.Exists(Path.Combine(cache, "gone")))
                throw new InvalidOperationException("Pruning left the empty folder of a deleted thumbnail behind.");
            if (!Directory.Exists(Path.Combine(cache, "pack", "nested")))
                throw new InvalidOperationException("Pruning deleted a folder that still holds a thumbnail.");

            // Pruning never creates a cache folder it did not have.
            string missing = Path.Combine(folder, "missing");
            if (CustomAvatarThumbnailCache.Prune(missing, ["Model.vrm"]).Count != 0
                || Directory.Exists(missing))
                throw new InvalidOperationException("Pruning a missing cache folder misbehaved.");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    // Portrait work list: a bulk run of missing pictures that trickles behind the requests made by
    // previewing or applying an avatar, skips models that are already photographed or unusable, and
    // pauses while a performance runs.
    private static void RunCustomAvatarThumbnailQueueSelfTest()
    {
        string folder = Path.Combine(Path.GetTempPath(), "beatarenhax-queue-selftest-" + Guid.NewGuid().ToString("N"));
        string avatars = Path.Combine(folder, "CustomAvatars");
        _ = Directory.CreateDirectory(avatars);
        try
        {
            CustomAvatarModel Model(string id)
            {
                return new()
                {
                    Id = id,
                    Path = Path.Combine(avatars, id),
                    DisplayName = id,
                    Document = new GltfDocument(),
                    Bones = [],
                };
            }

            CustomAvatarModel first = Model("first.vrm");
            CustomAvatarModel second = Model("second.vrm");
            CustomAvatarModel third = Model("third.vrm");
            CustomAvatarModel broken = Model("broken.vrm");
            broken.Error = "unreadable";

            const float interval = 0.1f;
            CustomAvatarThumbnailQueue queue = new();
            // The run takes every usable model with no picture; the unusable one is left out.
            int added = queue.AddMissing([first, second, broken, third], avatars);
            if (added != 3 || queue.BulkTotal != 3 || queue.BulkRemaining != 3)
                throw new InvalidOperationException($"Bulk queue self-test failed: {added} added, total {queue.BulkTotal}.");
            // A second press neither repeats work nor restarts the run.
            if (queue.AddMissing([first, second, third], avatars) != 0 || queue.BulkTotal != 3)
                throw new InvalidOperationException("A repeated bulk run queued the same models again.");

            // The run starts on its first model and then waits out the interval.
            if (!queue.TryTake(0f, interval, avatars, false, out CustomAvatarModel taken, out bool fromBulk)
                || taken != first || !fromBulk)
                throw new InvalidOperationException("The bulk run did not start on its first model.");
            // A paused run takes nothing, while a preview request still goes through immediately.
            queue.Request(second, avatars);
            if (queue.TryTake(0f, interval, avatars, true, out taken, out _) || taken != null)
                throw new InvalidOperationException("A paused bulk run still took a model.");
            _ = queue.Complete(false);
            if (!queue.TryTake(0.01f, interval, avatars, true, out taken, out fromBulk)
                || taken != second || fromBulk)
                throw new InvalidOperationException("A preview request was held back while the bulk run was paused.");
            _ = queue.Complete(false);
            // The requested model was pulled out of the run rather than photographed twice.
            if (queue.BulkRemaining != 1)
                throw new InvalidOperationException($"Pulling a model forward left {queue.BulkRemaining} owed.");
            if (queue.TryTake(0.05f, interval, avatars, false, out _, out _))
                throw new InvalidOperationException("The bulk run ignored its interval and hitched every frame.");

            // A preview request jumps ahead of the run even while a run model is in flight.
            if (!queue.TryTake(0.1f, interval, avatars, false, out taken, out _) || taken != third)
                throw new InvalidOperationException("The bulk run did not continue after its interval.");
            queue.Request(second, avatars);
            if (queue.TryTake(0.11f, interval, avatars, false, out CustomAvatarModel busy, out _) || busy != null)
                throw new InvalidOperationException("A second portrait started while the camera was busy.");
            _ = queue.Complete(false);
            if (!queue.TryTake(0.11f, interval, avatars, false, out taken, out fromBulk)
                || taken != second || fromBulk)
                throw new InvalidOperationException("A preview request did not jump ahead of the bulk run.");
            _ = queue.Complete(false);
            // The run is done and reports once how much it did. The model pulled forward by the
            // preview request still counts as run work, because it started out in the run.
            if (!queue.TryFinishBulk(out int total, out int captured, out int failed)
                || total != 3 || captured != 3 || failed != 0)
                throw new InvalidOperationException($"Finishing the run reported {total}/{captured}/{failed}.");
            if (queue.TryFinishBulk(out _, out _, out _))
                throw new InvalidOperationException("The finished run was reported twice.");

            // A picture captured by other means takes its model out of the run, and is not counted as
            // something the run did.
            _ = queue.AddMissing([first, second], avatars);
            _ = CustomAvatarThumbnailCache.Write(avatars, first.Id, [1], out _);
            if (!queue.TryTake(10f, interval, avatars, false, out taken, out _) || taken != second)
                throw new InvalidOperationException("The run did not skip the model that already had a picture.");
            _ = queue.Complete(false);
            if (queue.BulkRemaining != 0)
                throw new InvalidOperationException($"The skipped model stayed owed ({queue.BulkRemaining}).");
            if (!queue.TryFinishBulk(out total, out captured, out failed) || total != 2 || captured != 1 || failed != 0)
                throw new InvalidOperationException($"The skipped model was still counted ({total}/{captured}/{failed}).");

            // A failed portrait is counted, not retried, and does not stop the run.
            _ = queue.AddMissing([third], avatars);
            if (!queue.TryTake(20f, interval, avatars, false, out taken, out _) || taken != third)
                throw new InvalidOperationException("The new run did not start on its model.");
            _ = queue.Complete(true);
            if (!queue.TryFinishBulk(out total, out captured, out failed) || total != 1 || captured != 0 || failed != 1)
                throw new InvalidOperationException($"A failed portrait was not counted ({total}/{captured}/{failed}).");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch { }
        }
    }

    // ---- tests added in the code-health pass: malformed avatar input ----

    private static void RunTgaSelfTest()
    {
        // 1x2 pixels, first row red and second row blue, at 16 and 24 bits, stored top-down and bottom-up.
        byte[] red = [255, 0, 0, 255], blue = [0, 0, 255, 255];
        foreach ((int bits, byte[] pixels) in new[] { (16, (byte[])[0x00, 0x7C, 0x1F, 0x00]), (24, [0, 0, 255, 255, 0, 0]) })
            foreach (bool topDown in new[] { true, false })
            {
                byte[] file = [0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 2, 0, (byte)bits, (byte)(topDown ? 0x20 : 0), .. pixels];
                byte[] rgba = TgaDecoder.Decode(file, out int width, out int height);
                // The result is bottom row first.
                byte[] expected = topDown ? [.. blue, .. red] : [.. red, .. blue];
                if (width != 1 || height != 2 || rgba == null || !rgba.SequenceEqual(expected))
                    throw new InvalidOperationException($"TGA self-test failed: {bits} bits, top-down={topDown}, got {(rgba == null ? "null" : string.Join(",", rgba))}");
            }
    }

    private static void RegisterNewAvatarTests()
    {
        Check("TGA decoder", RunTgaSelfTest);
        Check("FBX parent cycle does not recurse forever", RunFbxParentCycleSelfTest);
        Check("FBX out-of-range vertex indices are skipped", RunFbxOutOfRangeVertexSelfTest);
        Check("FBX zlib array claiming a huge size", RunFbxHugeArraySelfTest);
        Check("glTF accessor with a huge count", RunGltfHugeCountSelfTest);
        Check("glTF non-integer JSON numbers", RunGltfNonIntegerSelfTest);
        Check("VRM humanoid bone index out of range", RunVrmBoneIndexSelfTest);
    }

    private const long MalformedInputAllocationLimit = 64L * 1024 * 1024;

    // Runs `action` with a fresh temp folder, deleted afterwards.
    private static void WithAvatarFolder(string prefix, Action<string> action)
    {
        string folder = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(folder);
        try { action(folder); }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    private static CustomAvatarModel LoadAvatarBytes(string folder, string fileName, byte[] bytes, out long allocated)
    {
        string path = Path.Combine(folder, fileName);
        File.WriteAllBytes(path, bytes);
        long before = GC.GetAllocatedBytesForCurrentThread();
        CustomAvatarModel model = CustomAvatarModel.Load(folder, path);
        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return model;
    }

    private static void ExpectIndicesInRange(CustomAvatarModel model, string label)
    {
        GltfDocument doc = model.Document;
        foreach ((HumanoidBone bone, int node) in model.Bones)
            if (node < 0 || node >= doc.Nodes.Count)
                throw new InvalidOperationException($"{label}: {bone} maps to node {node} of {doc.Nodes.Count}.");
        foreach (GltfDocument.Node node in doc.Nodes)
            if (node.Parent >= doc.Nodes.Count || node.Mesh >= doc.Meshes.Count || node.Skin >= doc.Skins.Count)
                throw new InvalidOperationException($"{label}: node '{node.Name}' has an out-of-range index.");
        foreach (GltfDocument.Skin skin in doc.Skins)
            if (skin.Joints.Any(joint => joint < 0 || joint >= doc.Nodes.Count))
                throw new InvalidOperationException($"{label}: a skin joint is out of range.");
    }

    // Covers: FbxImporter breaking parent cycles (two models parenting each other, one parenting
    // itself) instead of overflowing the stack in BuildNodes/Resolve/Global. A stack overflow cannot be
    // caught, so reaching the assertions at all is part of the test.
    private static void RunFbxParentCycleSelfTest() => WithAvatarFolder("beatarenhax-fbx-cycle-selftest-", folder =>
                                                            {
                                                                foreach (bool ascii in new[] { false, true })
                                                                {
                                                                    string label = ascii ? "ASCII FBX with a parent cycle" : "binary FBX with a parent cycle";
                                                                    CustomAvatarModel model = LoadAvatarBytes(folder, ascii ? "cycle-ascii.fbx" : "cycle.fbx",
                                                                        SyntheticFbx.Build(false, ascii, parentCycle: true), out _);
                                                                    if (!model.IsValid) throw new InvalidOperationException(label + " was rejected: " + model.Error);
                                                                    ExpectIndicesInRange(model, label);
                                                                    GltfDocument doc = model.Document;
                                                                    for (int i = 0; i < doc.Nodes.Count; i++)
                                                                    {
                                                                        HashSet<int> seen = [];
                                                                        for (int n = i; n >= 0; n = doc.Nodes[n].Parent)
                                                                            if (!seen.Add(n)) throw new InvalidOperationException($"{label}: node '{doc.Nodes[i].Name}' is still in a parent cycle.");
                                                                    }
                                                                }
                                                            });

    // Covers: FbxImporter skipping polygons that reference a vertex index past the vertex array instead
    // of throwing or emitting garbage indices.
    private static void RunFbxOutOfRangeVertexSelfTest() => WithAvatarFolder("beatarenhax-fbx-vertex-selftest-", folder =>
                                                                 {
                                                                     foreach (bool ascii in new[] { false, true })
                                                                     {
                                                                         string label = ascii ? "ASCII FBX with a bad vertex index" : "binary FBX with a bad vertex index";
                                                                         CustomAvatarModel model = LoadAvatarBytes(folder, ascii ? "badvertex-ascii.fbx" : "badvertex.fbx",
                                                                             SyntheticFbx.Build(false, ascii, outOfRangeVertex: true), out _);
                                                                         if (!model.IsValid) throw new InvalidOperationException(label + " was rejected: " + model.Error);
                                                                         GltfDocument.Primitive primitive = model.Document.Meshes[0].Primitives[0];
                                                                         _ = model.Document.ReadFloats(primitive.Attributes["POSITION"], out int vertexCount);
                                                                         int[] indices = model.Document.ReadIndices(primitive.Indices, out _);
                                                                         if (indices.Length != 6 || indices.Any(index => index < 0 || index >= vertexCount))
                                                                             throw new InvalidOperationException($"{label}: {indices.Length} indices over {vertexCount} vertices.");
                                                                     }
                                                                 });

    // Covers: FbxReader refusing a zlib array whose declared size is far beyond what its compressed data
    // can hold, with InvalidDataException and without allocating the claimed size first.
    private static void RunFbxHugeArraySelfTest()
    {
        byte[] file = SyntheticFbx.BuildHugeArray(50_000_000); // claims 400 MB of doubles
        long before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            _ = FbxReader.Read(file);
            throw new InvalidOperationException("A truncated huge FBX array was accepted.");
        }
        catch (InvalidDataException) { }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated > MalformedInputAllocationLimit)
            throw new InvalidOperationException($"Reading the bad array allocated {allocated / (1024 * 1024)} MB.");
        WithAvatarFolder("beatarenhax-fbx-huge-selftest-", folder =>
        {
            if (LoadAvatarBytes(folder, "huge.fbx", file, out _).IsValid)
                throw new InvalidOperationException("A model with a corrupt array was accepted.");
        });
    }

    // Covers: GltfDocument clamping (or rejecting) an accessor whose count is far larger than its buffer
    // data, without allocating for the claimed count.
    private static void RunGltfHugeCountSelfTest() => WithAvatarFolder("beatarenhax-gltf-count-selftest-", folder =>
                                                           {
                                                               byte[] bytes = SyntheticVrm.Build(patchJson: json => Replace(json,
                                                                   "\"componentType\":5126,\"count\":4,\"type\":\"VEC3\"",
                                                                   "\"componentType\":5126,\"count\":100000000,\"type\":\"VEC3\""));
                                                               CustomAvatarModel model = LoadAvatarBytes(folder, "huge-count.vrm", bytes, out long allocated);
                                                               if (allocated > MalformedInputAllocationLimit)
                                                                   throw new InvalidOperationException($"Loading the bad accessor allocated {allocated / (1024 * 1024)} MB.");
                                                               if (model.IsValid)
                                                               {
                                                                   GltfDocument.Primitive primitive = model.Document.Meshes[0].Primitives[0];
                                                                   float[] positions = model.Document.ReadFloats(primitive.Attributes["POSITION"], out int count);
                                                                   if (count > 4 || (positions != null && positions.Length > 4 * 3))
                                                                       throw new InvalidOperationException($"The accessor kept {count} elements from 4 elements of data.");
                                                               }
                                                           });

    // Covers: GltfDocument reading integer properties with TryGetInt32, so a non-integer number falls
    // back to the property default instead of throwing.
    private static void RunGltfNonIntegerSelfTest() => WithAvatarFolder("beatarenhax-gltf-number-selftest-", folder =>
                                                            {
                                                                byte[] bytes = SyntheticVrm.Build(patchJson: json =>
                                                                {
                                                                    json = Replace(json, "\"scene\":0,", "\"scene\":0.5,");
                                                                    int first = json.IndexOf("\"byteOffset\":0,", StringComparison.Ordinal);
                                                                    return first < 0
                                                                        ? throw new InvalidOperationException("Fixture JSON has no zero byteOffset.")
                                                                        : json[..first] + "\"byteOffset\":0.0," + json[(first + "\"byteOffset\":0,".Length)..];
                                                                });
                                                                CustomAvatarModel model = LoadAvatarBytes(folder, "non-integer.vrm", bytes, out _);
                                                                if (!model.IsValid) throw new InvalidOperationException("Non-integer JSON numbers broke the model: " + model.Error);
                                                            });

    // Covers: VRM humanoid node indices validated at parse time; an out-of-range index is ignored and the
    // bone is found by name instead.
    private static void RunVrmBoneIndexSelfTest() => WithAvatarFolder("beatarenhax-vrm-index-selftest-", folder =>
                                                          {
                                                              byte[] bytes = SyntheticVrm.Build(patchJson: json =>
                                                              {
                                                                  json = Replace(json, "{\"bone\":\"hips\",\"node\":0}", "{\"bone\":\"hips\",\"node\":999}");
                                                                  json = Replace(json, "{\"bone\":\"head\",\"node\":4}", "{\"bone\":\"head\",\"node\":999}");
                                                                  return Replace(json, "{\"bone\":\"leftHand\",\"node\":8}", "{\"bone\":\"leftHand\",\"node\":2147483647}");
                                                              });
                                                              CustomAvatarModel model = LoadAvatarBytes(folder, "bad-bones.vrm", bytes, out _);
                                                              if (!model.IsValid) throw new InvalidOperationException("An out-of-range VRM bone index broke the model: " + model.Error);
                                                              ExpectIndicesInRange(model, "VRM with bad bone indices");
                                                              foreach ((HumanoidBone bone, string name) in new[]
                                                                  { (HumanoidBone.Hips, "Hips"), (HumanoidBone.Head, "Head"), (HumanoidBone.LeftHand, "LeftHand") })
                                                                  if (model.Document.Nodes[model.Bones[bone]].Name != name)
                                                                      throw new InvalidOperationException($"{bone} was not resolved by name.");
                                                          });

    private static string Replace(string text, string oldValue, string newValue) => !text.Contains(oldValue, StringComparison.Ordinal)
            ? throw new InvalidOperationException("Fixture JSON does not contain: " + oldValue)
            : text.Replace(oldValue, newValue, StringComparison.Ordinal);
}
