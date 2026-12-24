using System;
using System.Collections;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BeatArenhax
{
    // Loading the DTXMania skin textures and sprites for the virtual drum screen, and freeing them.
    internal static partial class VirtualScreenPatches
    {
        private const int ChipHeight = 64;
        private const int IconFrameCount = 8;
        private const int IconTop = 128;
        private const int PadSize = 96;
        private const int FireCellSize = 150;
        private const int JudgmentCellWidth = 250;
        private const int JudgmentCellHeight = 170;
        private const int JudgmentGradeCount = 5;

        private static void LoadSkin(Screen screen, string skin)
        {
            screen.Chips = LoadTexture(Path.Combine(skin, "Graphics", "7_chips_drums.png"), 718, 640);
            screen.Pads = LoadTexture(Path.Combine(skin, "Graphics", "7_pads.png"), 384, 288);
            screen.Fire = LoadOptionalTexture(Path.Combine(skin, "Graphics", "ScreenPlayDrums chip fire.png"), 1800, 1500, true);
            screen.Judgments = LoadOptionalTexture(Path.Combine(skin, "Graphics", "7_judge strings.png"), 1250, 4080);
            screen.ChipSprites = new Sprite[VirtualScreenLayout.LaneCount];
            screen.PadSprites = new Sprite[VirtualScreenLayout.LaneCount];
            screen.Icons = new Sprite[VirtualScreenLayout.LaneCount, IconFrameCount];
            int[] chipX = [70, 126, 190, 246, 302, 358, 428, 538];
            int[] chipWidth = [56, 64, 56, 56, 56, 74, 48, 74];
            int[] padX = [96, 0, 96, 192, 288, 192, 288, 0];
            int[] padY = [0, 96, 96, 96, 96, 0, 0, 0];
            for (int i = 0; i < VirtualScreenLayout.PlayableLaneCount; i++)
            {
                screen.ChipSprites[i] = SpriteAt(screen.Chips, chipX[i], 0, chipWidth[i], ChipHeight);
                screen.PadSprites[i] = SpriteAt(screen.Pads, padX[i], padY[i], PadSize, PadSize);
                // Only HH, crash, ride and left crash have animated icons.
                if (i is 0 or 5 or 6 or 7)
                    for (int frame = 0; frame < IconFrameCount; frame++)
                        screen.Icons[i, frame] = SpriteAt(screen.Chips, chipX[i], IconTop + (ChipHeight * frame), chipWidth[i], ChipHeight);
            }
            screen.PadSprites[VirtualScreenLayout.LeftPedalKey] = SpriteAt(screen.Pads, 96, 192, PadSize, PadSize);
            screen.PadSprites[VirtualScreenLayout.RightPedalKey] = SpriteAt(screen.Pads, 0, 192, PadSize, PadSize);
            screen.ChipSprites[VirtualScreenLayout.LeftPedalKey] = SpriteAt(screen.Chips, VirtualScreenLayout.LeftPedalChipX, 0, VirtualScreenLayout.LeftPedalChipWidth, ChipHeight);
            screen.ChipSprites[VirtualScreenLayout.RightPedalKey] = SpriteAt(screen.Chips, 0, 0, 70, ChipHeight);
            for (int frame = 0; frame < IconFrameCount; frame++)
            {
                screen.Icons[VirtualScreenLayout.LeftPedalKey, frame] = SpriteAt(screen.Chips, VirtualScreenLayout.LeftPedalChipX, IconTop + (ChipHeight * frame), VirtualScreenLayout.LeftPedalChipWidth, ChipHeight);
                screen.Icons[VirtualScreenLayout.RightPedalKey, frame] = SpriteAt(screen.Chips, 0, IconTop + (ChipHeight * frame), 70, ChipHeight);
            }
            if (screen.Fire != null)
            {
                screen.FireSprites = new Sprite[VirtualScreenLayout.LaneCount, VirtualScreenLayout.FireFrameCount];
                for (int key = 0; key < VirtualScreenLayout.LaneCount; key++)
                    for (int frame = 0; frame < VirtualScreenLayout.FireFrameCount; frame++)
                        screen.FireSprites[key, frame] = SpriteAt(screen.Fire, frame * FireCellSize, VirtualScreenLayout.FireRow(key) * FireCellSize, FireCellSize, FireCellSize);
            }
            if (screen.Judgments != null)
            {
                screen.JudgmentSprites = new Sprite[JudgmentGradeCount, VirtualScreenLayout.JudgeFrameCount];
                for (int grade = 0; grade < JudgmentGradeCount; grade++)
                    for (int frame = 0; frame < VirtualScreenLayout.JudgeFrameCount; frame++)
                        screen.JudgmentSprites[grade, frame] = SpriteAt(screen.Judgments, grade * JudgmentCellWidth, frame * JudgmentCellHeight, JudgmentCellWidth, JudgmentCellHeight);
            }
        }

        // Grayscale copies of the chips and icons, used for automatic (non-playable) notes.
        private static void LoadGraySkin(Screen screen, string skin)
        {
            screen.GrayChips = LoadTexture(Path.Combine(skin, "Graphics", "7_chips_drums.png"), 718, 640, gray: true);
            screen.GrayChipSprites = new Sprite[VirtualScreenLayout.LaneCount];
            screen.GrayIcons = new Sprite[VirtualScreenLayout.LaneCount, IconFrameCount];
            for (int key = 0; key < VirtualScreenLayout.LaneCount; key++)
            {
                screen.GrayChipSprites[key] = Sprite.Create(screen.GrayChips, screen.ChipSprites[key].rect, new Vector2(0.5f, 0.5f), 100f);
                for (int frame = 0; frame < IconFrameCount; frame++)
                    if (screen.Icons[key, frame] != null)
                        screen.GrayIcons[key, frame] = Sprite.Create(screen.GrayChips, screen.Icons[key, frame].rect, new Vector2(0.5f, 0.5f), 100f);
            }
        }

        private static Texture2D LoadTexture(string path, int width, int height, bool fire = false, bool gray = false)
        {
            Texture2D texture = new(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path), !fire && !gray))
                    throw new InvalidDataException("Could not decode " + path);
                if (texture.width < width || texture.height < height)
                    throw new InvalidDataException($"Skin texture {path} is too small: {texture.width}x{texture.height}.");
                if (fire || gray)
                {
                    Il2CppStructArray<Color32> pixels = texture.GetPixels32();
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        Color32 pixel = pixels[i];
                        if (fire) VirtualScreenLayout.FirePixel(ref pixel.r, ref pixel.g, ref pixel.b, ref pixel.a);
                        if (gray) pixel.r = pixel.g = pixel.b = VirtualScreenLayout.GrayPixel(pixel.r, pixel.g, pixel.b);
                        pixels[i] = pixel;
                    }
                    texture.SetPixels32(pixels);
                    texture.Apply(false, true);
                }
                return texture;
            }
            catch
            {
                UnityEngine.Object.Destroy(texture);
                throw;
            }
        }

        private static Texture2D LoadOptionalTexture(string path, int width, int height, bool fire = false)
        {
            try { return LoadTexture(path, width, height, fire); }
            catch (Exception e)
            {
                Plugin.L.LogWarning("Virtual screen optional feedback texture unavailable: " + path + ": " + e.Message);
                return null;
            }
        }

        // Skin coordinates are top-down; Unity texture rects are bottom-up.
        private static Sprite SpriteAt(Texture2D texture, int x, int y, int width, int height) =>
            Sprite.Create(texture, new Rect(x, texture.height - y - height, width, height), new Vector2(0.5f, 0.5f), 100f);

        private static void Destroy(Screen screen)
        {
            if (screen.Root != null) UnityEngine.Object.Destroy(screen.Root);
            DestroyAll(screen.ChipSprites);
            DestroyAll(screen.GrayChipSprites);
            DestroyAll(screen.GrayIcons);
            DestroyAll(screen.PadSprites);
            DestroyAll(screen.Icons);
            DestroyAll(screen.FireSprites);
            DestroyAll(screen.JudgmentSprites);
            DestroyAll(new UnityEngine.Object[] { screen.Chips, screen.GrayChips, screen.Pads, screen.Fire, screen.Judgments });
        }

        // Destroys every live Unity object in a one- or two-dimensional array; null arrays and entries are skipped.
        private static void DestroyAll(IEnumerable objects)
        {
            if (objects == null) return;
            foreach (UnityEngine.Object obj in objects)
                if (obj != null) UnityEngine.Object.Destroy(obj);
        }
    }
}
