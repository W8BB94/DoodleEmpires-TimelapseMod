using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// ============================================================================
//  DATA STRUCTURES (compact GZip-compressed binary delta timeline)
// ============================================================================

public class TimelapseNationUpdate
{
    public int id;
    public string name;
    public byte r;
    public byte g;
    public byte b;
}

public class TimelapseFrame
{
    public int turn;
    public bool isLivePreview;
    public List<TimelapseNationUpdate> nationUpdates = new List<TimelapseNationUpdate>();
    public int[] pixelIndices = Array.Empty<int>();
    public int[] kingdomIds = Array.Empty<int>();
}

public class TimelapseData
{
    public const int Magic = 0x4C544544; // "DETL"
    public const int FormatVersion = 1;

    public int minX;
    public int minY;
    public int rawWidth;
    public int rawHeight;
    public int step = 1;
    public int width;
    public int height;
    public byte[] baseTerrain = Array.Empty<byte>(); // 0=water,1=flat,2=hills,3=mountain,4=jungle,5=desert,6=forest,7=tundra
    public List<TimelapseFrame> frames = new List<TimelapseFrame>();
    public bool isLegacySnapshot;

    public TimelapseData CloneForPreview()
    {
        return new TimelapseData
        {
            minX = minX,
            minY = minY,
            rawWidth = rawWidth,
            rawHeight = rawHeight,
            step = step,
            width = width,
            height = height,
            baseTerrain = baseTerrain,
            frames = new List<TimelapseFrame>(frames),
            isLegacySnapshot = isLegacySnapshot
        };
    }

    public byte[] SerializeCompressed()
    {
        if (width <= 0 || height <= 0 || baseTerrain == null || baseTerrain.Length != width * height)
        {
            return null;
        }

        using MemoryStream outStream = new MemoryStream();
        using (GZipStream gz = new GZipStream(outStream, System.IO.Compression.CompressionLevel.Fastest, true))
        using (BinaryWriter bw = new BinaryWriter(gz, Encoding.UTF8, true))
        {
            bw.Write(Magic);
            bw.Write(FormatVersion);
            bw.Write(minX);
            bw.Write(minY);
            bw.Write(rawWidth);
            bw.Write(rawHeight);
            bw.Write(step);
            bw.Write(width);
            bw.Write(height);

            // RLE encode baseTerrain
            byte[] rle = RleEncode(baseTerrain);
            bw.Write(rle.Length);
            bw.Write(rle);

            int frameCount = 0;
            for (int i = 0; i < frames.Count; i++)
            {
                if (!frames[i].isLivePreview) frameCount++;
            }
            bw.Write(frameCount);

            for (int i = 0; i < frames.Count; i++)
            {
                TimelapseFrame f = frames[i];
                if (f.isLivePreview) continue;
                bw.Write(f.turn);
                bw.Write(f.nationUpdates.Count);
                for (int n = 0; n < f.nationUpdates.Count; n++)
                {
                    TimelapseNationUpdate nu = f.nationUpdates[n];
                    bw.Write(nu.id);
                    bw.Write(nu.name ?? string.Empty);
                    bw.Write(nu.r);
                    bw.Write(nu.g);
                    bw.Write(nu.b);
                }
                int dCount = f.pixelIndices.Length;
                bw.Write(dCount);
                for (int d = 0; d < dCount; d++)
                {
                    bw.Write(f.pixelIndices[d]);
                    bw.Write(f.kingdomIds[d]);
                }
            }
        }
        return outStream.ToArray();
    }

    public static TimelapseData DeserializeCompressed(byte[] compressed)
    {
        if (compressed == null || compressed.Length < 10)
        {
            return null;
        }
        try
        {
            using MemoryStream inStream = new MemoryStream(compressed);
            using GZipStream gz = new GZipStream(inStream, CompressionMode.Decompress);
            using BinaryReader br = new BinaryReader(gz, Encoding.UTF8);

            int magic = br.ReadInt32();
            if (magic != Magic) return null;
            int version = br.ReadInt32();
            if (version != FormatVersion) return null;

            TimelapseData data = new TimelapseData
            {
                minX = br.ReadInt32(),
                minY = br.ReadInt32(),
                rawWidth = br.ReadInt32(),
                rawHeight = br.ReadInt32(),
                step = Math.Max(1, br.ReadInt32()),
                width = br.ReadInt32(),
                height = br.ReadInt32()
            };

            int rleLen = br.ReadInt32();
            byte[] rle = br.ReadBytes(rleLen);
            data.baseTerrain = RleDecode(rle, data.width * data.height);
            if (data.baseTerrain == null) return null;

            int frameCount = br.ReadInt32();
            data.frames = new List<TimelapseFrame>(Mathf.Clamp(frameCount, 0, 50000));
            for (int i = 0; i < frameCount; i++)
            {
                TimelapseFrame f = new TimelapseFrame { turn = br.ReadInt32() };
                int nCount = br.ReadInt32();
                f.nationUpdates = new List<TimelapseNationUpdate>(Math.Max(0, nCount));
                for (int n = 0; n < nCount; n++)
                {
                    f.nationUpdates.Add(new TimelapseNationUpdate
                    {
                        id = br.ReadInt32(),
                        name = br.ReadString(),
                        r = br.ReadByte(),
                        g = br.ReadByte(),
                        b = br.ReadByte()
                    });
                }
                int dCount = br.ReadInt32();
                f.pixelIndices = new int[dCount];
                f.kingdomIds = new int[dCount];
                for (int d = 0; d < dCount; d++)
                {
                    f.pixelIndices[d] = br.ReadInt32();
                    f.kingdomIds[d] = br.ReadInt32();
                }
                data.frames.Add(f);
            }
            return data;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[Timelapse] Failed to deserialize timelapse data: " + ex.Message);
            return null;
        }
    }

    private static byte[] RleEncode(byte[] src)
    {
        using MemoryStream ms = new MemoryStream(src.Length / 8 + 16);
        int i = 0;
        while (i < src.Length)
        {
            byte val = src[i];
            int run = 1;
            while (i + run < src.Length && src[i + run] == val && run < 255)
            {
                run++;
            }
            ms.WriteByte((byte)run);
            ms.WriteByte(val);
            i += run;
        }
        return ms.ToArray();
    }

    private static byte[] RleDecode(byte[] rle, int expectedLen)
    {
        if (expectedLen <= 0 || expectedLen > 16000000) return null;
        byte[] dst = new byte[expectedLen];
        int outIdx = 0;
        for (int i = 0; i + 1 < rle.Length; i += 2)
        {
            int run = rle[i];
            byte val = rle[i + 1];
            if (outIdx + run > expectedLen) return null;
            for (int r = 0; r < run; r++)
            {
                dst[outIdx++] = val;
            }
        }
        return outIdx == expectedLen ? dst : null;
    }

    public static byte MapTerrainIndexToCode(int terrainIndex)
    {
        switch (terrainIndex)
        {
            case 0: return 1; // flat
            case 1: return 2; // hills
            case 2: return 3; // mountain
            case 4: return 4; // jungle
            case 5: return 5; // desert
            case 6: return 6; // forest
            case 7: return 7; // tundra
            default: return 0; // water / empty
        }
    }

    public static Color32 GetTerrainColor(byte code)
    {
        switch (code)
        {
            case 1: return new Color32(255, 255, 255, 255); // flat #FFFFFF
            case 2: return new Color32(128, 128, 128, 255); // hills #808080
            case 3: return new Color32(48, 48, 48, 255);    // mountain #303030
            case 4: return new Color32(159, 159, 159, 255); // jungle #9F9F9F
            case 5: return new Color32(207, 207, 207, 255); // desert #CFCFCF
            case 6: return new Color32(188, 188, 188, 255); // forest #BCBCBC
            case 7: return new Color32(229, 229, 229, 255); // tundra #E5E5E5
            default: return new Color32(39, 62, 94, 255);   // ocean #273E5E
        }
    }
}

// ============================================================================
//  RECORDER (captures deltas each turn and persists inside GameSaveData)
// ============================================================================

public static class TimelapseRecorder
{
    private static TimelapseData activeData;
    private static readonly Dictionary<int, int> prevClaimed = new Dictionary<int, int>();
    private static readonly Dictionary<int, (string name, byte r, byte g, byte b)> knownNations =
        new Dictionary<int, (string, byte, byte, byte)>();

    public static bool HasActiveWorld => activeData != null && activeData.width > 0 && activeData.height > 0;

    public static void Clear()
    {
        activeData = null;
        prevClaimed.Clear();
        knownNations.Clear();
    }

    public static void BeginNewWorld(TilemapManager tm)
    {
        if (tm == null || tm.tileDataDict == null || tm.tileDataDict.Count == 0)
        {
            Clear();
            return;
        }

        activeData = BuildBaseFromTilemap(tm);
        prevClaimed.Clear();
        knownNations.Clear();

        if (activeData != null)
        {
            TimelapseFrame frame0 = ComputeDeltaFrame(tm, 0, true, false);
            activeData.frames.Add(frame0);
        }
    }

    public static void LoadOrInit(TilemapManager tm, GameSaveData loadedData)
    {
        if (tm == null || tm.tileDataDict == null || tm.tileDataDict.Count == 0)
        {
            Clear();
            return;
        }

        TimelapseData loaded = null;
        if (loadedData != null)
        {
            byte[] sidecar = TimelapseMod.LoadPendingSidecar();
            if (sidecar != null && sidecar.Length > 0)
            {
                loaded = TimelapseData.DeserializeCompressed(sidecar);
            }
        }

        if (loaded != null && loaded.width > 0 && loaded.height > 0 && loaded.frames.Count > 0)
        {
            activeData = loaded;
            RebuildStateFromHistory(activeData);
            // Make sure any tiles modified right on load match state (no-op if identical).
            TimelapseFrame sync = ComputeDeltaFrame(tm, loadedData.turns, false, false);
            if (sync.pixelIndices.Length > 0 || sync.nationUpdates.Count > 0)
            {
                activeData.frames.Add(sync);
            }
        }
        else
        {
            activeData = BuildBaseFromTilemap(tm);
            prevClaimed.Clear();
            knownNations.Clear();
            int startTurn = loadedData != null ? loadedData.turns : 0;
            if (activeData != null)
            {
                activeData.frames.Add(ComputeDeltaFrame(tm, startTurn, true, false));
            }
        }
    }

    public static void CaptureCurrentTurn(TilemapManager tm, int completedTurn)
    {
        if (tm == null || tm.tileDataDict == null || tm.tileDataDict.Count == 0)
        {
            return;
        }
        if (activeData == null)
        {
            BeginNewWorld(tm);
            if (activeData == null) return;
        }

        TimelapseFrame frame = ComputeDeltaFrame(tm, completedTurn, true, false);
        activeData.frames.Add(frame);
    }

    public static TimelapseData BuildPreviewData(TilemapManager tm, int currentTurn)
    {
        if (activeData == null && tm != null)
        {
            BeginNewWorld(tm);
        }
        if (activeData == null)
        {
            return null;
        }

        TimelapseData preview = activeData.CloneForPreview();
        if (tm != null && tm.tileDataDict != null && tm.tileDataDict.Count > 0)
        {
            TimelapseFrame live = ComputeDeltaFrame(tm, currentTurn, false, true);
            if (live.pixelIndices.Length > 0 || live.nationUpdates.Count > 0)
            {
                preview.frames.Add(live);
            }
        }
        return preview;
    }

    public static byte[] SerializeForSave()
    {
        return activeData != null ? activeData.SerializeCompressed() : null;
    }

    public static TimelapseData BuildFromSaveData(GameSaveData saveData)
    {
        if (saveData == null) return null;

        byte[] sidecar = TimelapseMod.TryLoadSidecarForCurrentSave();
        if (sidecar != null && sidecar.Length > 0)
        {
            TimelapseData tl = TimelapseData.DeserializeCompressed(sidecar);
            if (tl != null && tl.frames.Count > 0)
            {
                return tl;
            }
        }

        // Legacy save fallback: synthesize a single-frame snapshot from saved claimed tiles.
        if (saveData.tiles == null || saveData.tiles.Count == 0)
        {
            return null;
        }

        int minX = int.MaxValue, minY = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue;
        for (int i = 0; i < saveData.tiles.Count; i++)
        {
            SerializableVector3Int pos = saveData.tiles[i].position;
            if (pos.x < minX) minX = pos.x;
            if (pos.y < minY) minY = pos.y;
            if (pos.x > maxX) maxX = pos.x;
            if (pos.y > maxY) maxY = pos.y;
        }

        int pad = 6;
        minX -= pad; minY -= pad; maxX += pad; maxY += pad;
        int rawW = Mathf.Max(1, maxX - minX + 1);
        int rawH = Mathf.Max(1, maxY - minY + 1);
        int step = (rawW * rawH > 2500000) ? 2 : 1;
        int w = (rawW + step - 1) / step;
        int h = (rawH + step - 1) / step;

        TimelapseData data = new TimelapseData
        {
            minX = minX,
            minY = minY,
            rawWidth = rawW,
            rawHeight = rawH,
            step = step,
            width = w,
            height = h,
            baseTerrain = new byte[w * h],
            isLegacySnapshot = true
        };

        TimelapseFrame frame = new TimelapseFrame { turn = saveData.turns };
        if (saveData.kingdoms != null)
        {
            for (int i = 0; i < saveData.kingdoms.Count; i++)
            {
                KingdomSaveData k = saveData.kingdoms[i];
                Color32 c = k.color.ToColor();
                frame.nationUpdates.Add(new TimelapseNationUpdate
                {
                    id = k.ID,
                    name = string.IsNullOrEmpty(k.name) ? ("Nation " + k.ID) : k.name,
                    r = c.r,
                    g = c.g,
                    b = c.b
                });
            }
        }

        Dictionary<int, int> claimed = new Dictionary<int, int>(saveData.tiles.Count);
        for (int i = 0; i < saveData.tiles.Count; i++)
        {
            TileSaveData t = saveData.tiles[i];
            int px = (t.position.x - minX) / step;
            int py = (t.position.y - minY) / step;
            if (px < 0 || py < 0 || px >= w || py >= h) continue;
            int pIdx = py * w + px;
            data.baseTerrain[pIdx] = TimelapseData.MapTerrainIndexToCode(t.terrainIndex);
            if (t.kingdomIndex >= 1)
            {
                claimed[pIdx] = t.kingdomIndex;
            }
        }

        frame.pixelIndices = new int[claimed.Count];
        frame.kingdomIds = new int[claimed.Count];
        int idx = 0;
        foreach (KeyValuePair<int, int> kv in claimed)
        {
            frame.pixelIndices[idx] = kv.Key;
            frame.kingdomIds[idx] = kv.Value;
            idx++;
        }
        data.frames.Add(frame);
        return data;
    }

    private static TimelapseData BuildBaseFromTilemap(TilemapManager tm)
    {
        int minX = int.MaxValue, minY = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue;
        bool hasLand = false;

        foreach (KeyValuePair<Vector3Int, TileData> kv in tm.tileDataDict)
        {
            if (kv.Value.terrainIndex == 3) continue; // water / empty
            if (tm.tilemap != null && !tm.tilemap.HasTile(kv.Key)) continue;
            Vector3Int p = kv.Key;
            if (p.x < minX) minX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.x > maxX) maxX = p.x;
            if (p.y > maxY) maxY = p.y;
            hasLand = true;
        }

        if (!hasLand) return null;

        int rawW = maxX - minX + 1;
        int rawH = maxY - minY + 1;
        int step = ((long)rawW * rawH > 2500000L) ? 2 : 1;
        int w = (rawW + step - 1) / step;
        int h = (rawH + step - 1) / step;

        byte[] baseTerrain = new byte[w * h];
        foreach (KeyValuePair<Vector3Int, TileData> kv in tm.tileDataDict)
        {
            if (kv.Value.terrainIndex == 3) continue;
            if (tm.tilemap != null && !tm.tilemap.HasTile(kv.Key)) continue;
            int px = (kv.Key.x - minX) / step;
            int py = (kv.Key.y - minY) / step;
            if (px < 0 || py < 0 || px >= w || py >= h) continue;
            byte code = TimelapseData.MapTerrainIndexToCode(kv.Value.terrainIndex);
            int pIdx = py * w + px;
            if (baseTerrain[pIdx] == 0 || step == 1)
            {
                baseTerrain[pIdx] = code;
            }
        }

        return new TimelapseData
        {
            minX = minX,
            minY = minY,
            rawWidth = rawW,
            rawHeight = rawH,
            step = step,
            width = w,
            height = h,
            baseTerrain = baseTerrain
        };
    }

    private static void RebuildStateFromHistory(TimelapseData data)
    {
        prevClaimed.Clear();
        knownNations.Clear();
        for (int i = 0; i < data.frames.Count; i++)
        {
            TimelapseFrame f = data.frames[i];
            for (int n = 0; n < f.nationUpdates.Count; n++)
            {
                TimelapseNationUpdate nu = f.nationUpdates[n];
                knownNations[nu.id] = (nu.name, nu.r, nu.g, nu.b);
            }
            for (int d = 0; d < f.pixelIndices.Length; d++)
            {
                int kId = f.kingdomIds[d];
                if (kId <= 0)
                {
                    prevClaimed.Remove(f.pixelIndices[d]);
                }
                else
                {
                    prevClaimed[f.pixelIndices[d]] = kId;
                }
            }
        }
    }

    private static TimelapseFrame ComputeDeltaFrame(TilemapManager tm, int turn, bool commit, bool isLive)
    {
        TimelapseFrame frame = new TimelapseFrame { turn = turn, isLivePreview = isLive };

        // 1. Nation updates (new or renamed/recolored)
        if (tm.nations != null)
        {
            for (int i = 0; i < tm.nations.Count; i++)
            {
                Nations nat = tm.nations[i];
                if (nat == null || nat.ID <= 0) continue;
                Color32 c = nat.color;
                string nm = string.IsNullOrEmpty(nat.name) ? ("Nation " + nat.ID) : nat.name;
                if (!knownNations.TryGetValue(nat.ID, out var prev) ||
                    prev.name != nm || prev.r != c.r || prev.g != c.g || prev.b != c.b)
                {
                    frame.nationUpdates.Add(new TimelapseNationUpdate
                    {
                        id = nat.ID,
                        name = nm,
                        r = c.r,
                        g = c.g,
                        b = c.b
                    });
                    if (commit)
                    {
                        knownNations[nat.ID] = (nm, c.r, c.g, c.b);
                    }
                }
            }
        }

        // 2. Tile diffs (sparse: only claimed tiles compared against prevClaimed)
        int minX = activeData.minX;
        int minY = activeData.minY;
        int step = activeData.step;
        int w = activeData.width;
        int h = activeData.height;

        Dictionary<int, int> currClaimed = new Dictionary<int, int>(prevClaimed.Count + 64);
        foreach (KeyValuePair<Vector3Int, TileData> kv in tm.tileDataDict)
        {
            int kId = kv.Value.kingdomIndex;
            if (kId < 1) continue;
            int px = (kv.Key.x - minX) / step;
            int py = (kv.Key.y - minY) / step;
            if (px < 0 || py < 0 || px >= w || py >= h) continue;
            currClaimed[py * w + px] = kId;
        }

        List<int> changedIdx = new List<int>();
        List<int> changedKid = new List<int>();

        foreach (KeyValuePair<int, int> kv in currClaimed)
        {
            if (!prevClaimed.TryGetValue(kv.Key, out int oldKid) || oldKid != kv.Value)
            {
                changedIdx.Add(kv.Key);
                changedKid.Add(kv.Value);
            }
        }
        foreach (KeyValuePair<int, int> kv in prevClaimed)
        {
            if (!currClaimed.ContainsKey(kv.Key))
            {
                changedIdx.Add(kv.Key);
                changedKid.Add(0);
            }
        }

        frame.pixelIndices = changedIdx.ToArray();
        frame.kingdomIds = changedKid.ToArray();

        if (commit)
        {
            for (int i = 0; i < changedIdx.Count; i++)
            {
                if (changedKid[i] <= 0)
                    prevClaimed.Remove(changedIdx[i]);
                else
                    prevClaimed[changedIdx[i]] = changedKid[i];
            }
        }

        return frame;
    }
}

// ============================================================================
//  BOOTSTRAP & UI (authentic sticky-note & crumpled-paper Timelapse viewer)
// ============================================================================

public static class TimelapseBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        TryAttachInWorldButton();
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        TimelapseUI.CloseIfOpen();
        TryAttachInWorldButton();
    }

    public static void TryAttachInWorldButton()
    {
        TilemapManager tm = UnityEngine.Object.FindAnyObjectByType<TilemapManager>();
        if (tm == null) return; // Main Menu or Map Maker

        if (GameObject.Find("TimelapseInWorldButton") != null) return;

        Canvas targetCanvas = null;
        if (tm.modeText != null)
        {
            targetCanvas = tm.modeText.GetComponentInParent<Canvas>();
        }
        if (targetCanvas == null)
        {
            Canvas[] canvases = UnityEngine.Object.FindObjectsOfType<Canvas>();
            foreach (Canvas c in canvases)
            {
                if (c.renderMode == RenderMode.ScreenSpaceOverlay && c.gameObject.activeInHierarchy)
                {
                    targetCanvas = c;
                    break;
                }
            }
        }
        if (targetCanvas == null) return;

        drawCard dc = UnityEngine.Object.FindAnyObjectByType<drawCard>();
        TMP_FontAsset font = TimelapseUI.FindGameFont(dc != null ? dc.turnText : null);
        Sprite noteSprite = TimelapseUI.FindSpriteByName("NoteRecolor");

        GameObject btnObj = new GameObject("TimelapseInWorldButton", typeof(RectTransform), typeof(Image), typeof(Button));
        btnObj.transform.SetParent(targetCanvas.transform, false);

        RectTransform rt = btnObj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 0f);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-10f, 68f); // right above the Political Mode ribbon
        rt.sizeDelta = new Vector2(92f, 24f);

        Image img = btnObj.GetComponent<Image>();
        if (noteSprite != null) img.sprite = noteSprite;
        img.color = new Color(1f, 0.94f, 0.48f, 1f);

        Button btn = btnObj.GetComponent<Button>();
        ColorBlock cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(1f, 1f, 0.85f, 1f);
        cb.pressedColor = new Color(0.85f, 0.82f, 0.55f, 1f);
        btn.colors = cb;
        btn.onClick.AddListener(() =>
        {
            TilemapManager curTm = UnityEngine.Object.FindAnyObjectByType<TilemapManager>();
            drawCard curCard = UnityEngine.Object.FindAnyObjectByType<drawCard>();
            int curTurn = curCard != null ? curCard.turnCount : 0;
            TimelapseData preview = TimelapseRecorder.BuildPreviewData(curTm, curTurn);
            if (preview != null)
            {
                TimelapseUI.Open(preview, SceneManager.GetActiveScene().name);
            }
        });

        // Hand-drawn play icon
        GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        iconObj.transform.SetParent(btnObj.transform, false);
        RectTransform iconRt = iconObj.GetComponent<RectTransform>();
        iconRt.anchorMin = new Vector2(0f, 0.5f);
        iconRt.anchorMax = new Vector2(0f, 0.5f);
        iconRt.pivot = new Vector2(0f, 0.5f);
        iconRt.anchoredPosition = new Vector2(6f, 0f);
        iconRt.sizeDelta = new Vector2(14f, 14f);
        Image iconImg = iconObj.GetComponent<Image>();
        iconImg.sprite = TimelapseUI.GetIcon(TimelapseIcon.Play);
        iconImg.color = Color.black;
        iconImg.raycastTarget = false;

        // Label
        GameObject lblObj = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        lblObj.transform.SetParent(btnObj.transform, false);
        RectTransform lblRt = lblObj.GetComponent<RectTransform>();
        lblRt.anchorMin = Vector2.zero;
        lblRt.anchorMax = Vector2.one;
        lblRt.offsetMin = new Vector2(21f, 1f);
        lblRt.offsetMax = new Vector2(-4f, -1f);
        TextMeshProUGUI lbl = lblObj.GetComponent<TextMeshProUGUI>();
        if (font != null) lbl.font = font;
        lbl.text = "Timelapse";
        lbl.color = Color.black;
        lbl.fontSize = 11f;
        lbl.alignment = TextAlignmentOptions.Center;
        lbl.enableWordWrapping = false;
        lbl.raycastTarget = false;

        // Hide the in-world Timelapse button while the pre-game Weights/setup screen is active.
        TimelapseButtonVisibility vis = btnObj.AddComponent<TimelapseButtonVisibility>();
        vis.weightsPanel = targetCanvas.transform.Find("Exit Menu/Weights")?.gameObject;
    }
}

public class TimelapseButtonVisibility : MonoBehaviour
{
    public GameObject weightsPanel;
    private Image img;
    private Button btn;
    private GameObject iconObj;
    private GameObject labelObj;

    private void Awake()
    {
        img = GetComponent<Image>();
        btn = GetComponent<Button>();
        Transform ic = transform.Find("Icon");
        Transform lb = transform.Find("Label");
        if (ic != null) iconObj = ic.gameObject;
        if (lb != null) labelObj = lb.gameObject;
    }

    private void Update()
    {
        bool hide = weightsPanel != null && weightsPanel.activeInHierarchy;
        if (img != null && img.enabled == hide) img.enabled = !hide;
        if (btn != null && btn.enabled == hide) btn.enabled = !hide;
        if (iconObj != null && iconObj.activeSelf == hide) iconObj.SetActive(!hide);
        if (labelObj != null && labelObj.activeSelf == hide) labelObj.SetActive(!hide);
    }
}

public enum TimelapseIcon
{
    Play,
    Pause,
    StepBack,
    StepForward,
    First,
    Last,
    Close
}

public class TimelapseUI : MonoBehaviour, IPointerDownHandler, IDragHandler, IScrollHandler
{
    private static TimelapseUI instance;
    private static int closedFrame = -1;

    public static bool IsOpen => instance != null && instance.rootPanel != null && instance.rootPanel.activeSelf;
    public static bool ClosedThisFrame => closedFrame == Time.frameCount;

    private static readonly float[] Speeds = { 1f, 2f, 5f, 10f, 25f };
    private static readonly Dictionary<TimelapseIcon, Sprite> iconCache = new Dictionary<TimelapseIcon, Sprite>();

    private GameObject rootPanel;
    private RawImage mapImage;
    private RectTransform mapRect;
    private RectTransform viewportRect;
    private AspectRatioFitter aspectFitter;
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI statusText;
    private TextMeshProUGUI speedText;
    private TextMeshProUGUI bordersText;
    private Image playPauseIcon;
    private Slider scrubber;
    private bool suppressSlider;

    private GameObject hoverBox;
    private Image hoverSwatch;
    private TextMeshProUGUI hoverLabel;

    private TimelapseData data;
    private Texture2D texture;
    private int[] currentOwners;
    private int[][] undoPrevOwners;
    private readonly Dictionary<int, (string name, Color32 color)> nations = new Dictionary<int, (string, Color32)>();
    private readonly List<Dictionary<int, (string name, Color32 color)>> nationSnapshots =
        new List<Dictionary<int, (string, Color32)>>();
    private Color32[] pixels;
    private int[] tileCountsCache;
    private int[] nationCountsCache;

    private int currentFrame;
    private bool isPlaying;
    private int speedIndex = 1; // 2x default
    private bool showBorders = true;
    private float playAccum;

    private float zoom = 1f;
    private Vector2 pan = Vector2.zero;
    private Vector2 lastDragPos;

    public static void Open(TimelapseData tlData, string label)
    {
        if (tlData == null || tlData.frames == null || tlData.frames.Count == 0)
        {
            return;
        }
        EnsureInstance();
        instance.LoadAndShow(tlData, label);
    }

    public static void CloseIfOpen()
    {
        if (instance != null && instance.rootPanel != null && instance.rootPanel.activeSelf)
        {
            instance.Close();
        }
    }

    private static void EnsureInstance()
    {
        if (instance != null) return;
        GameObject go = new GameObject("TimelapseCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(TimelapseUI));
        DontDestroyOnLoad(go);

        Canvas c = go.GetComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 500;

        CanvasScaler cs = go.GetComponent<CanvasScaler>();
        cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        cs.referenceResolution = new Vector2(800f, 600f);
        cs.matchWidthOrHeight = 0.5f;

        instance = go.GetComponent<TimelapseUI>();
        instance.BuildUI();
    }

    public static TMP_FontAsset FindGameFont(TMP_Text hint = null)
    {
        if (hint != null && hint.font != null) return hint.font;
        TMP_FontAsset[] loaded = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        foreach (TMP_FontAsset f in loaded)
        {
            if (f != null && f.name.Contains("PermanentMarker-Regular")) return f;
        }
        return TMP_Settings.defaultFontAsset;
    }

    public static Sprite FindSpriteByName(string nameContains)
    {
        Sprite[] sprites = Resources.FindObjectsOfTypeAll<Sprite>();
        foreach (Sprite s in sprites)
        {
            if (s != null && s.name == nameContains) return s;
        }
        foreach (Sprite s in sprites)
        {
            if (s != null && s.name.IndexOf(nameContains, StringComparison.OrdinalIgnoreCase) >= 0) return s;
        }
        return null;
    }

    public static Sprite GetIcon(TimelapseIcon icon)
    {
        if (iconCache.TryGetValue(icon, out Sprite cached) && cached != null)
        {
            return cached;
        }
        int sz = 48;
        Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Color32[] cols = new Color32[sz * sz];
        Color32 clear = new Color32(0, 0, 0, 0);
        Color32 ink = new Color32(255, 255, 255, 255); // tinted via Image.color
        for (int i = 0; i < cols.Length; i++) cols[i] = clear;

        Action<int, int, int, int> rect = (x0, y0, x1, y1) =>
        {
            for (int y = Math.Max(0, y0); y <= Math.Min(sz - 1, y1); y++)
                for (int x = Math.Max(0, x0); x <= Math.Min(sz - 1, x1); x++)
                    cols[y * sz + x] = ink;
        };

        Action<float, float, float, float, float, float> tri = (ax, ay, bx, by, cx, cy) =>
        {
            float d1, d2, d3;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    d1 = (x - bx) * (ay - by) - (ax - bx) * (y - by);
                    d2 = (x - cx) * (by - cy) - (bx - cx) * (y - cy);
                    d3 = (x - ax) * (cy - ay) - (cx - ax) * (y - ay);
                    bool hasNeg = (d1 < 0) || (d2 < 0) || (d3 < 0);
                    bool hasPos = (d1 > 0) || (d2 > 0) || (d3 > 0);
                    if (!(hasNeg && hasPos)) cols[y * sz + x] = ink;
                }
            }
        };

        Action<int, int, int, int, int> line = (x0, y0, x1, y1, r) =>
        {
            int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) + 1;
            for (int s = 0; s <= steps; s++)
            {
                float t = (float)s / steps;
                int px = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
                int py = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (dx * dx + dy * dy <= r * r)
                        {
                            int xx = px + dx, yy = py + dy;
                            if (xx >= 0 && xx < sz && yy >= 0 && yy < sz)
                                cols[yy * sz + xx] = ink;
                        }
            }
        };

        switch (icon)
        {
            case TimelapseIcon.Play:
                tri(12, 8, 12, 40, 40, 24);
                break;
            case TimelapseIcon.Pause:
                rect(11, 9, 20, 39);
                rect(28, 9, 37, 39);
                break;
            case TimelapseIcon.StepForward:
                tri(10, 10, 10, 38, 30, 24);
                rect(32, 10, 38, 38);
                break;
            case TimelapseIcon.StepBack:
                tri(38, 10, 38, 38, 18, 24);
                rect(10, 10, 16, 38);
                break;
            case TimelapseIcon.First:
                rect(7, 10, 12, 38);
                tri(27, 11, 27, 37, 14, 24);
                tri(41, 11, 41, 37, 28, 24);
                break;
            case TimelapseIcon.Last:
                tri(7, 11, 7, 37, 20, 24);
                tri(21, 11, 21, 37, 34, 24);
                rect(36, 10, 41, 38);
                break;
            case TimelapseIcon.Close:
                line(11, 11, 37, 37, 3);
                line(11, 37, 37, 11, 3);
                break;
        }

        tex.SetPixels32(cols);
        tex.Apply();
        Sprite spr = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f));
        iconCache[icon] = spr;
        return spr;
    }

    private void BuildUI()
    {
        TMP_FontAsset font = FindGameFont();
        Sprite noteSprite = FindSpriteByName("NoteRecolor");
        Sprite paperSprite = FindSpriteByName("Paper");

        // Dimmed backdrop
        rootPanel = new GameObject("TimelapseModal", typeof(RectTransform), typeof(Image));
        rootPanel.transform.SetParent(transform, false);
        RectTransform rootRt = rootPanel.GetComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.one;
        rootRt.offsetMin = Vector2.zero;
        rootRt.offsetMax = Vector2.zero;
        rootPanel.GetComponent<Image>().color = new Color(0.06f, 0.09f, 0.14f, 0.78f);

        // Crumpled-paper card
        GameObject card = new GameObject("Card", typeof(RectTransform), typeof(Image), typeof(Shadow));
        card.transform.SetParent(rootPanel.transform, false);
        RectTransform cardRt = card.GetComponent<RectTransform>();
        cardRt.anchorMin = new Vector2(0.06f, 0.06f);
        cardRt.anchorMax = new Vector2(0.94f, 0.94f);
        cardRt.offsetMin = Vector2.zero;
        cardRt.offsetMax = Vector2.zero;
        Image cardImg = card.GetComponent<Image>();
        if (paperSprite != null)
        {
            cardImg.sprite = paperSprite;
            cardImg.color = new Color(0.98f, 0.97f, 0.94f, 1f);
        }
        else
        {
            cardImg.color = new Color(0.95f, 0.93f, 0.87f, 1f);
        }
        Shadow sh = card.GetComponent<Shadow>();
        sh.effectColor = new Color(0f, 0f, 0f, 0.55f);
        sh.effectDistance = new Vector2(4f, -4f);

        // Title
        titleText = CreateText(card.transform, "Title", font, "WORLD TIMELAPSE", 19f, TextAlignmentOptions.Left, Color.black);
        RectTransform tRt = titleText.rectTransform;
        tRt.anchorMin = new Vector2(0f, 1f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.pivot = new Vector2(0.5f, 1f);
        tRt.offsetMin = new Vector2(18f, -38f);
        tRt.offsetMax = new Vector2(-52f, -6f);

        // Close X button (yellow sticky note)
        Button closeBtn = CreateStickyButton(card.transform, "CloseBtn", noteSprite, new Color(1f, 0.55f, 0.50f, 1f),
            TimelapseIcon.Close, Color.black, new Vector2(30f, 30f));
        RectTransform cRt = closeBtn.GetComponent<RectTransform>();
        cRt.anchorMin = new Vector2(1f, 1f);
        cRt.anchorMax = new Vector2(1f, 1f);
        cRt.pivot = new Vector2(1f, 1f);
        cRt.anchoredPosition = new Vector2(-10f, -8f);
        closeBtn.onClick.AddListener(Close);

        // Map Viewport (ocean background + mask + RawImage)
        GameObject vp = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        vp.transform.SetParent(card.transform, false);
        viewportRect = vp.GetComponent<RectTransform>();
        viewportRect.anchorMin = new Vector2(0f, 0f);
        viewportRect.anchorMax = new Vector2(1f, 1f);
        viewportRect.offsetMin = new Vector2(14f, 82f);
        viewportRect.offsetMax = new Vector2(-14f, -42f);
        Image vpImg = vp.GetComponent<Image>();
        vpImg.color = new Color32(39, 62, 94, 255); // ocean blue

        GameObject mapObj = new GameObject("MapImage", typeof(RectTransform), typeof(RawImage), typeof(AspectRatioFitter));
        mapObj.transform.SetParent(vp.transform, false);
        mapRect = mapObj.GetComponent<RectTransform>();
        mapRect.anchorMin = new Vector2(0.5f, 0.5f);
        mapRect.anchorMax = new Vector2(0.5f, 0.5f);
        mapRect.pivot = new Vector2(0.5f, 0.5f);
        mapRect.anchoredPosition = Vector2.zero;
        mapImage = mapObj.GetComponent<RawImage>();
        mapImage.raycastTarget = false;
        aspectFitter = mapObj.GetComponent<AspectRatioFitter>();
        aspectFitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        aspectFitter.aspectRatio = 16f / 9f;

        // Forward pointer/drag/scroll events on Viewport to this TimelapseUI component via EventTrigger
        EventTrigger trigger = vp.AddComponent<EventTrigger>();
        AddTrigger(trigger, EventTriggerType.PointerDown, (d) => OnPointerDown((PointerEventData)d));
        AddTrigger(trigger, EventTriggerType.Drag, (d) => OnDrag((PointerEventData)d));
        AddTrigger(trigger, EventTriggerType.Scroll, (d) => OnScroll((PointerEventData)d));

        // Hover tooltip inside viewport
        hoverBox = new GameObject("HoverTooltip", typeof(RectTransform), typeof(Image));
        hoverBox.transform.SetParent(vp.transform, false);
        RectTransform hbRt = hoverBox.GetComponent<RectTransform>();
        hbRt.anchorMin = new Vector2(0f, 1f);
        hbRt.anchorMax = new Vector2(0f, 1f);
        hbRt.pivot = new Vector2(0f, 1f);
        hbRt.anchoredPosition = new Vector2(8f, -8f);
        hbRt.sizeDelta = new Vector2(180f, 24f);
        hoverBox.GetComponent<Image>().color = new Color(0.08f, 0.08f, 0.08f, 0.80f);
        hoverBox.GetComponent<Image>().raycastTarget = false;

        GameObject swObj = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
        swObj.transform.SetParent(hoverBox.transform, false);
        RectTransform swRt = swObj.GetComponent<RectTransform>();
        swRt.anchorMin = new Vector2(0f, 0.5f);
        swRt.anchorMax = new Vector2(0f, 0.5f);
        swRt.pivot = new Vector2(0f, 0.5f);
        swRt.anchoredPosition = new Vector2(6f, 0f);
        swRt.sizeDelta = new Vector2(12f, 12f);
        hoverSwatch = swObj.GetComponent<Image>();
        hoverSwatch.raycastTarget = false;

        hoverLabel = CreateText(hoverBox.transform, "Name", font, "", 11f, TextAlignmentOptions.Left, Color.white);
        hoverLabel.rectTransform.anchorMin = Vector2.zero;
        hoverLabel.rectTransform.anchorMax = Vector2.one;
        hoverLabel.rectTransform.offsetMin = new Vector2(24f, 0f);
        hoverLabel.rectTransform.offsetMax = new Vector2(-6f, 0f);
        hoverBox.SetActive(false);

        // Status line above scrubber
        statusText = CreateText(card.transform, "Status", font, "Turn 0", 12f, TextAlignmentOptions.Center, new Color(0.12f, 0.12f, 0.12f, 1f));
        RectTransform stRt = statusText.rectTransform;
        stRt.anchorMin = new Vector2(0f, 0f);
        stRt.anchorMax = new Vector2(1f, 0f);
        stRt.offsetMin = new Vector2(14f, 58f);
        stRt.offsetMax = new Vector2(-14f, 79f);

        // Scrubber slider
        scrubber = CreateSlider(card.transform, noteSprite);
        RectTransform scRt = scrubber.GetComponent<RectTransform>();
        scRt.anchorMin = new Vector2(0f, 0f);
        scRt.anchorMax = new Vector2(1f, 0f);
        scRt.offsetMin = new Vector2(18f, 38f);
        scRt.offsetMax = new Vector2(-18f, 56f);
        scrubber.wholeNumbers = true;
        scrubber.onValueChanged.AddListener(OnScrubberChanged);

        // Bottom control buttons row
        GameObject row = new GameObject("Controls", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        row.transform.SetParent(card.transform, false);
        RectTransform rowRt = row.GetComponent<RectTransform>();
        rowRt.anchorMin = new Vector2(0f, 0f);
        rowRt.anchorMax = new Vector2(1f, 0f);
        rowRt.offsetMin = new Vector2(14f, 7f);
        rowRt.offsetMax = new Vector2(-14f, 36f);
        HorizontalLayoutGroup hlg = row.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = 6f;
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.childControlWidth = false;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        Color stickyYellow = new Color(1f, 0.94f, 0.50f, 1f);
        Color stickyGreen = new Color(0.60f, 0.94f, 0.56f, 1f);
        Color stickyBlue = new Color(0.62f, 0.85f, 1f, 1f);

        Button firstBtn = CreateStickyButton(row.transform, "First", noteSprite, stickyYellow, TimelapseIcon.First, Color.black, new Vector2(28f, 26f));
        firstBtn.onClick.AddListener(() => { Pause(); GoToFrame(0); });

        Button prevBtn = CreateStickyButton(row.transform, "Prev", noteSprite, stickyYellow, TimelapseIcon.StepBack, Color.black, new Vector2(28f, 26f));
        prevBtn.onClick.AddListener(() => { Pause(); GoToFrame(currentFrame - 1); });

        Button playBtn = CreateStickyButton(row.transform, "PlayPause", noteSprite, stickyGreen, TimelapseIcon.Play, Color.black, new Vector2(44f, 28f));
        playPauseIcon = playBtn.transform.Find("Icon").GetComponent<Image>();
        playBtn.onClick.AddListener(TogglePlay);

        Button nextBtn = CreateStickyButton(row.transform, "Next", noteSprite, stickyYellow, TimelapseIcon.StepForward, Color.black, new Vector2(28f, 26f));
        nextBtn.onClick.AddListener(() => { Pause(); GoToFrame(currentFrame + 1); });

        Button lastBtn = CreateStickyButton(row.transform, "Last", noteSprite, stickyYellow, TimelapseIcon.Last, Color.black, new Vector2(28f, 26f));
        lastBtn.onClick.AddListener(() => { Pause(); GoToFrame(data != null ? data.frames.Count - 1 : 0); });

        // Speed button
        Button speedBtn = CreateStickyTextButton(row.transform, "Speed", noteSprite, stickyBlue, font, "2x", new Vector2(46f, 26f));
        speedText = speedBtn.GetComponentInChildren<TextMeshProUGUI>();
        speedBtn.onClick.AddListener(() =>
        {
            speedIndex = (speedIndex + 1) % Speeds.Length;
            speedText.text = Speeds[speedIndex] + "x";
        });

        // Borders toggle
        Button bordersBtn = CreateStickyTextButton(row.transform, "Borders", noteSprite, stickyBlue, font, "Borders: ON", new Vector2(82f, 26f));
        bordersText = bordersBtn.GetComponentInChildren<TextMeshProUGUI>();
        bordersBtn.onClick.AddListener(() =>
        {
            showBorders = !showBorders;
            bordersText.text = showBorders ? "Borders: ON" : "Borders: OFF";
            RedrawAllPixels();
        });

        // Reset Zoom button
        Button resetBtn = CreateStickyTextButton(row.transform, "ResetZoom", noteSprite, stickyYellow, font, "Reset View", new Vector2(76f, 26f));
        resetBtn.onClick.AddListener(ResetView);

        rootPanel.SetActive(false);
    }

    private void LoadAndShow(TimelapseData tlData, string label)
    {
        data = tlData;
        titleText.text = string.IsNullOrEmpty(label) ? "WORLD TIMELAPSE" : (label.ToUpperInvariant() + " - TIMELAPSE");

        if (texture != null)
        {
            Destroy(texture);
        }
        texture = new Texture2D(data.width, data.height, TextureFormat.RGBA32, false);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        mapImage.texture = texture;
        aspectFitter.aspectRatio = (float)data.width / Mathf.Max(1, data.height);

        int count = data.width * data.height;
        pixels = new Color32[count];
        currentOwners = new int[count];
        nations.Clear();

        // Precompute undo buffers + nation snapshots + stats per frame for instant O(delta) scrubbing.
        int fc = data.frames.Count;
        undoPrevOwners = new int[fc][];
        nationSnapshots.Clear();
        tileCountsCache = new int[fc];
        nationCountsCache = new int[fc];

        int[] simOwners = new int[count];
        HashSet<int> activeNationIds = new HashSet<int>();
        Dictionary<int, int> nationTileCounts = new Dictionary<int, int>();
        Dictionary<int, (string name, Color32 color)> simNations = new Dictionary<int, (string, Color32)>();

        int totalClaimed = 0;
        for (int i = 0; i < fc; i++)
        {
            TimelapseFrame f = data.frames[i];
            for (int n = 0; n < f.nationUpdates.Count; n++)
            {
                TimelapseNationUpdate nu = f.nationUpdates[n];
                simNations[nu.id] = (nu.name, new Color32(nu.r, nu.g, nu.b, 255));
            }
            nationSnapshots.Add(new Dictionary<int, (string, Color32)>(simNations));

            int dLen = f.pixelIndices.Length;
            int[] prev = new int[dLen];
            for (int d = 0; d < dLen; d++)
            {
                int pIdx = f.pixelIndices[d];
                if (pIdx < 0 || pIdx >= count) continue;
                int oldId = simOwners[pIdx];
                int newId = f.kingdomIds[d];
                prev[d] = oldId;
                simOwners[pIdx] = newId;

                if (oldId != newId)
                {
                    if (oldId > 0)
                    {
                        totalClaimed--;
                        if (nationTileCounts.TryGetValue(oldId, out int oc))
                        {
                            if (oc <= 1) { nationTileCounts.Remove(oldId); activeNationIds.Remove(oldId); }
                            else nationTileCounts[oldId] = oc - 1;
                        }
                    }
                    if (newId > 0)
                    {
                        totalClaimed++;
                        if (nationTileCounts.TryGetValue(newId, out int nc))
                            nationTileCounts[newId] = nc + 1;
                        else
                        {
                            nationTileCounts[newId] = 1;
                            activeNationIds.Add(newId);
                        }
                    }
                }
            }
            undoPrevOwners[i] = prev;
            tileCountsCache[i] = totalClaimed;
            nationCountsCache[i] = activeNationIds.Count;
        }

        // Start at Frame 0 and auto-play if there are multiple frames.
        Array.Clear(currentOwners, 0, currentOwners.Length);
        currentFrame = -1;
        ResetView();

        suppressSlider = true;
        scrubber.minValue = 0;
        scrubber.maxValue = Math.Max(0, fc - 1);
        scrubber.value = 0;
        suppressSlider = false;

        rootPanel.SetActive(true);
        GoToFrame(0);
        if (fc > 1)
        {
            isPlaying = true;
            playAccum = 0f;
            UpdatePlayIcon();
        }
        else
        {
            Pause();
        }
    }

    private void Close()
    {
        Pause();
        closedFrame = Time.frameCount;
        if (rootPanel != null) rootPanel.SetActive(false);
        if (hoverBox != null) hoverBox.SetActive(false);
    }

    private void Pause()
    {
        isPlaying = false;
        UpdatePlayIcon();
    }

    private void TogglePlay()
    {
        if (data == null || data.frames.Count <= 1) return;
        if (!isPlaying && currentFrame >= data.frames.Count - 1)
        {
            GoToFrame(0);
        }
        isPlaying = !isPlaying;
        playAccum = 0f;
        UpdatePlayIcon();
    }

    private void UpdatePlayIcon()
    {
        if (playPauseIcon != null)
        {
            playPauseIcon.sprite = GetIcon(isPlaying ? TimelapseIcon.Pause : TimelapseIcon.Play);
        }
    }

    private void OnScrubberChanged(float val)
    {
        if (suppressSlider) return;
        Pause();
        GoToFrame(Mathf.RoundToInt(val));
    }

    private void GoToFrame(int target)
    {
        if (data == null || data.frames.Count == 0) return;
        target = Mathf.Clamp(target, 0, data.frames.Count - 1);
        if (target == currentFrame) return;

        bool fullRedraw = currentFrame < 0;
        HashSet<int> dirty = fullRedraw ? null : new HashSet<int>();

        if (target > currentFrame)
        {
            for (int f = currentFrame + 1; f <= target; f++)
            {
                TimelapseFrame fr = data.frames[f];
                for (int d = 0; d < fr.pixelIndices.Length; d++)
                {
                    int pIdx = fr.pixelIndices[d];
                    if (pIdx < 0 || pIdx >= currentOwners.Length) continue;
                    currentOwners[pIdx] = fr.kingdomIds[d];
                    if (dirty != null) MarkDirtyWithNeighbors(dirty, pIdx);
                }
            }
        }
        else
        {
            for (int f = currentFrame; f > target; f--)
            {
                TimelapseFrame fr = data.frames[f];
                int[] prev = undoPrevOwners[f];
                for (int d = fr.pixelIndices.Length - 1; d >= 0; d--)
                {
                    int pIdx = fr.pixelIndices[d];
                    if (pIdx < 0 || pIdx >= currentOwners.Length) continue;
                    currentOwners[pIdx] = prev[d];
                    if (dirty != null) MarkDirtyWithNeighbors(dirty, pIdx);
                }
            }
        }

        currentFrame = target;
        nations.Clear();
        foreach (KeyValuePair<int, (string, Color32)> kv in nationSnapshots[target])
        {
            nations[kv.Key] = kv.Value;
        }

        if (fullRedraw)
        {
            RedrawAllPixels();
        }
        else if (dirty.Count > 0)
        {
            foreach (int pIdx in dirty)
            {
                pixels[pIdx] = ComputePixelColor(pIdx);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
        }

        suppressSlider = true;
        scrubber.value = currentFrame;
        suppressSlider = false;

        UpdateStatusText();
    }

    private void MarkDirtyWithNeighbors(HashSet<int> dirty, int pIdx)
    {
        dirty.Add(pIdx);
        if (!showBorders) return;
        int w = data.width;
        int h = data.height;
        int x = pIdx % w;
        int y = pIdx / w;
        if (x > 0) dirty.Add(pIdx - 1);
        if (x + 1 < w) dirty.Add(pIdx + 1);
        if (y > 0) dirty.Add(pIdx - w);
        if (y + 1 < h) dirty.Add(pIdx + w);
    }

    private void RedrawAllPixels()
    {
        if (data == null || texture == null || pixels == null) return;
        int count = pixels.Length;
        for (int i = 0; i < count; i++)
        {
            pixels[i] = ComputePixelColor(i);
        }
        texture.SetPixels32(pixels);
        texture.Apply(false);
    }

    private Color32 ComputePixelColor(int pIdx)
    {
        int owner = currentOwners[pIdx];
        if (owner <= 0)
        {
            return TimelapseData.GetTerrainColor(data.baseTerrain[pIdx]);
        }

        Color32 baseCol;
        if (nations.TryGetValue(owner, out var nat))
        {
            baseCol = nat.color;
        }
        else
        {
            baseCol = new Color32(180, 180, 180, 255);
        }

        if (showBorders)
        {
            int w = data.width;
            int h = data.height;
            int x = pIdx % w;
            int y = pIdx / w;
            bool edge =
                (x > 0 && currentOwners[pIdx - 1] != owner) ||
                (x + 1 < w && currentOwners[pIdx + 1] != owner) ||
                (y > 0 && currentOwners[pIdx - w] != owner) ||
                (y + 1 < h && currentOwners[pIdx + w] != owner);
            if (edge)
            {
                return new Color32(
                    (byte)(baseCol.r * 0.72f),
                    (byte)(baseCol.g * 0.72f),
                    (byte)(baseCol.b * 0.72f),
                    255
                );
            }
        }
        return baseCol;
    }

    private void UpdateStatusText()
    {
        TimelapseFrame f = data.frames[currentFrame];
        string turnLabel = f.isLivePreview ? $"Turn {f.turn} (Live)" : $"Turn {f.turn}";
        string extra = "";
        if (data.isLegacySnapshot)
        {
            extra = "  |  Legacy save (play & re-save to record future turns)";
        }
        else if (data.frames.Count == 1)
        {
            extra = "  |  Play turns & draw cards to record progression";
        }
        statusText.text = $"{turnLabel}  ({currentFrame + 1}/{data.frames.Count})  •  {nationCountsCache[currentFrame]} Nations  •  {tileCountsCache[currentFrame]:N0} Tiles{extra}";
    }

    private void ResetView()
    {
        zoom = 1f;
        pan = Vector2.zero;
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        if (mapRect == null) return;
        mapRect.localScale = new Vector3(zoom, zoom, 1f);
        mapRect.anchoredPosition = pan;
    }

    private void Update()
    {
        if (!IsOpen) return;

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            Close();
            return;
        }
        if (Input.GetKeyDown(KeyCode.Space))
        {
            TogglePlay();
        }
        if (Input.GetKeyDown(KeyCode.RightArrow))
        {
            Pause();
            GoToFrame(currentFrame + 1);
        }
        if (Input.GetKeyDown(KeyCode.LeftArrow))
        {
            Pause();
            GoToFrame(currentFrame - 1);
        }
        if (Input.GetKeyDown(KeyCode.Home))
        {
            Pause();
            GoToFrame(0);
        }
        if (Input.GetKeyDown(KeyCode.End))
        {
            Pause();
            GoToFrame(data.frames.Count - 1);
        }

        if (isPlaying && data != null && data.frames.Count > 1)
        {
            playAccum += Time.unscaledDeltaTime * Speeds[speedIndex];
            if (playAccum >= 1f)
            {
                int adv = Mathf.FloorToInt(playAccum);
                playAccum -= adv;
                int next = currentFrame + adv;
                if (next >= data.frames.Count - 1)
                {
                    GoToFrame(data.frames.Count - 1);
                    Pause();
                }
                else
                {
                    GoToFrame(next);
                }
            }
        }

        UpdateHoverTooltip();
    }

    private void UpdateHoverTooltip()
    {
        if (data == null || mapRect == null || viewportRect == null || currentOwners == null) return;
        if (!RectTransformUtility.RectangleContainsScreenPoint(viewportRect, Input.mousePosition, null))
        {
            hoverBox.SetActive(false);
            return;
        }
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(mapRect, Input.mousePosition, null, out Vector2 local))
        {
            hoverBox.SetActive(false);
            return;
        }
        Rect r = mapRect.rect;
        float u = (local.x - r.xMin) / r.width;
        float v = (local.y - r.yMin) / r.height;
        int px = Mathf.FloorToInt(u * data.width);
        int py = Mathf.FloorToInt(v * data.height);
        if (px < 0 || py < 0 || px >= data.width || py >= data.height)
        {
            hoverBox.SetActive(false);
            return;
        }
        int owner = currentOwners[py * data.width + px];
        if (owner > 0 && nations.TryGetValue(owner, out var nat))
        {
            hoverSwatch.color = nat.color;
            hoverLabel.text = nat.name;
            hoverBox.SetActive(true);
        }
        else
        {
            hoverBox.SetActive(false);
        }
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        lastDragPos = eventData.position;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!IsOpen) return;
        Vector2 delta = eventData.position - lastDragPos;
        lastDragPos = eventData.position;
        Canvas c = GetComponent<Canvas>();
        float scale = c != null ? c.scaleFactor : 1f;
        pan += delta / Mathf.Max(0.01f, scale);
        ApplyTransform();
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (!IsOpen) return;
        float factor = eventData.scrollDelta.y > 0f ? 1.2f : (1f / 1.2f);
        zoom = Mathf.Clamp(zoom * factor, 1f, 12f);
        if (zoom <= 1.01f)
        {
            pan = Vector2.zero;
        }
        ApplyTransform();
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action<BaseEventData> cb)
    {
        EventTrigger.Entry entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener((d) => cb(d));
        trigger.triggers.Add(entry);
    }

    private static TextMeshProUGUI CreateText(Transform parent, string name, TMP_FontAsset font, string text,
        float size, TextAlignmentOptions align, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI t = go.GetComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.alignment = align;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    private static Button CreateStickyButton(Transform parent, string name, Sprite noteSprite, Color bg,
        TimelapseIcon icon, Color iconColor, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        go.GetComponent<RectTransform>().sizeDelta = size;
        Image img = go.GetComponent<Image>();
        if (noteSprite != null) img.sprite = noteSprite;
        img.color = bg;

        GameObject ic = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        ic.transform.SetParent(go.transform, false);
        RectTransform icRt = ic.GetComponent<RectTransform>();
        icRt.anchorMin = new Vector2(0.18f, 0.18f);
        icRt.anchorMax = new Vector2(0.82f, 0.82f);
        icRt.offsetMin = Vector2.zero;
        icRt.offsetMax = Vector2.zero;
        Image icImg = ic.GetComponent<Image>();
        icImg.sprite = GetIcon(icon);
        icImg.color = iconColor;
        icImg.preserveAspect = true;
        icImg.raycastTarget = false;

        return go.GetComponent<Button>();
    }

    private static Button CreateStickyTextButton(Transform parent, string name, Sprite noteSprite, Color bg,
        TMP_FontAsset font, string label, Vector2 size)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        go.GetComponent<RectTransform>().sizeDelta = size;
        Image img = go.GetComponent<Image>();
        if (noteSprite != null) img.sprite = noteSprite;
        img.color = bg;

        TextMeshProUGUI txt = CreateText(go.transform, "Text", font, label, 11f, TextAlignmentOptions.Center, Color.black);
        txt.rectTransform.anchorMin = Vector2.zero;
        txt.rectTransform.anchorMax = Vector2.one;
        txt.rectTransform.offsetMin = new Vector2(2f, 0f);
        txt.rectTransform.offsetMax = new Vector2(-2f, 0f);
        txt.enableWordWrapping = false;

        return go.GetComponent<Button>();
    }

    private static Slider CreateSlider(Transform parent, Sprite noteSprite)
    {
        GameObject go = new GameObject("Scrubber", typeof(RectTransform), typeof(Slider));
        go.transform.SetParent(parent, false);

        GameObject bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(go.transform, false);
        RectTransform bgRt = bg.GetComponent<RectTransform>();
        bgRt.anchorMin = new Vector2(0f, 0.30f);
        bgRt.anchorMax = new Vector2(1f, 0.70f);
        bgRt.offsetMin = Vector2.zero;
        bgRt.offsetMax = Vector2.zero;
        bg.GetComponent<Image>().color = new Color(0.25f, 0.25f, 0.25f, 0.35f);

        GameObject fillArea = new GameObject("Fill Area", typeof(RectTransform));
        fillArea.transform.SetParent(go.transform, false);
        RectTransform faRt = fillArea.GetComponent<RectTransform>();
        faRt.anchorMin = new Vector2(0f, 0.30f);
        faRt.anchorMax = new Vector2(1f, 0.70f);
        faRt.offsetMin = new Vector2(0f, 0f);
        faRt.offsetMax = new Vector2(0f, 0f);

        GameObject fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(fillArea.transform, false);
        RectTransform fRt = fill.GetComponent<RectTransform>();
        fRt.sizeDelta = Vector2.zero;
        fill.GetComponent<Image>().color = new Color(0.32f, 0.65f, 0.92f, 0.95f);

        GameObject handleArea = new GameObject("Handle Slide Area", typeof(RectTransform));
        handleArea.transform.SetParent(go.transform, false);
        RectTransform haRt = handleArea.GetComponent<RectTransform>();
        haRt.anchorMin = Vector2.zero;
        haRt.anchorMax = Vector2.one;
        haRt.offsetMin = new Vector2(6f, 0f);
        haRt.offsetMax = new Vector2(-6f, 0f);

        GameObject handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handle.transform.SetParent(handleArea.transform, false);
        RectTransform hRt = handle.GetComponent<RectTransform>();
        hRt.sizeDelta = new Vector2(14f, 18f);
        Image hImg = handle.GetComponent<Image>();
        if (noteSprite != null) hImg.sprite = noteSprite;
        hImg.color = new Color(1f, 0.90f, 0.35f, 1f);

        Slider s = go.GetComponent<Slider>();
        s.fillRect = fRt;
        s.handleRect = hRt;
        s.targetGraphic = hImg;
        s.direction = Slider.Direction.LeftToRight;
        return s;
    }
}
