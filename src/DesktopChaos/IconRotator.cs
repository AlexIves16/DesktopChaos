namespace DesktopChaos;

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

/// <summary>
/// Manages real icon rotation by creating rotated HICON copies.
/// 
/// How it works:
/// 1. Get the original HICON from the ListView's ImageList
/// 2. Extract the bitmap from the HICON
/// 3. Rotate the bitmap by the desired angle
/// 4. Create a new HICON from the rotated bitmap
/// 5. Set the new HICON via LVM_SETITEM
/// 
/// To keep performance reasonable, we pre-cache rotation frames
/// (36 frames at 10° increments) for each icon in the active pool.
/// We also only rotate icons in the current active pool (10-20% of total).
/// </summary>
public sealed class IconRotator : IDisposable
{
    private IntPtr _listview;
    private IntPtr _process;
    private IntPtr _sharedMem;
    private IntPtr _imageList;

    // Cache: icon index -> angle -> rotated HICON
    private readonly Dictionary<int, Dictionary<int, IntPtr>> _rotationCache = [];

    // Original HICONs for icons we've modified (to restore later)
    private readonly Dictionary<int, IntPtr> _originalIcons = [];

    // Current rotation angles per icon (in degrees, 0-359)
    private readonly Dictionary<int, int> _currentAngles = [];

    // Icon size (typically 48x48 or 256x256 on modern Windows)
    private Size _iconSize = new(48, 48);

    public IconRotator(IntPtr listview, IntPtr process, IntPtr sharedMem)
    {
        _listview = listview;
        _process = process;
        _sharedMem = sharedMem;
    }

    /// <summary>
    /// Initialize: get the ImageList handle and determine icon size.
    /// Must be called after Connect().
    /// </summary>
    public bool Initialize()
    {
        try
        {
            // Get the large ImageList handle from the ListView
            _imageList = NativeMethods.SendMessage(_listview, NativeMethods.LVM_GETIMAGELIST,
                (IntPtr)NativeMethods.LVSIL_NORMAL, IntPtr.Zero);

            if (_imageList == IntPtr.Zero)
            {
                Log.Warn("Could not get ListView ImageList handle");
                return false;
            }

            Log.Info($"IconRotator: ImageList handle=0x{_imageList:X8}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"IconRotator init failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Pre-cache rotation frames for icons in the active pool.
    /// Generates rotated HICONs at 10° increments (36 frames per icon).
    /// </summary>
    public void PreCacheIcons(HashSet<int> iconIndices)
    {
        foreach (int idx in iconIndices)
        {
            if (_rotationCache.ContainsKey(idx)) continue;

            IntPtr originalIcon = GetOriginalHIcon(idx);
            if (originalIcon == IntPtr.Zero) continue;

            _originalIcons[idx] = originalIcon;

            // Pre-generate rotated versions at 10° increments
            var frames = new Dictionary<int, IntPtr>();
            for (int angle = 0; angle < 360; angle += 10)
            {
                if (angle == 0)
                {
                    frames[angle] = originalIcon; // 0° = original
                }
                else
                {
                    IntPtr rotated = CreateRotatedIcon(originalIcon, angle);
                    if (rotated != IntPtr.Zero)
                        frames[angle] = rotated;
                }
            }
            _rotationCache[idx] = frames;
        }
    }

    /// <summary>
    /// Set the rotation angle for a specific icon (updates the HICON in the ListView).
    /// </summary>
    public void SetRotation(int idx, float angleDegrees)
    {
        // Snap to nearest 10° for cached frame
        int snapped = ((int)Math.Round(angleDegrees / 10f) * 10) % 360;
        if (snapped < 0) snapped += 360;

        if (!_rotationCache.TryGetValue(idx, out var frames)) return;
        if (!frames.TryGetValue(snapped, out IntPtr hIcon)) return;

        int prevAngle = _currentAngles.GetValueOrDefault(idx, -1);
        if (prevAngle == snapped) return; // no change needed

        _currentAngles[idx] = snapped;

        // Set the rotated icon via LVM_SETITEM
        SetItemImage(idx, hIcon);
    }

    /// <summary>
    /// Remove cached frames for icons no longer in the active pool.
    /// Restores their original HICONs.
    /// </summary>
    public void ReleaseIcons(HashSet<int> keepIndices)
    {
        var toRemove = new List<int>();
        foreach (var idx in _rotationCache.Keys)
        {
            if (keepIndices.Contains(idx)) continue;

            // Restore original icon
            if (_originalIcons.TryGetValue(idx, out IntPtr origIcon))
            {
                SetItemImage(idx, origIcon);
            }

            // Destroy cached rotated icons (except the original at 0°)
            if (_rotationCache.TryGetValue(idx, out var frames))
            {
                foreach (var (angle, hIcon) in frames)
                {
                    if (angle != 0 && hIcon != IntPtr.Zero && hIcon != origIcon)
                    {
                        NativeMethods.DestroyIcon(hIcon);
                    }
                }
            }

            toRemove.Add(idx);
        }

        foreach (var idx in toRemove)
        {
            _rotationCache.Remove(idx);
            _originalIcons.Remove(idx);
            _currentAngles.Remove(idx);
        }
    }

    /// <summary>
    /// Restore all icons to their original state.
    /// </summary>
    public void RestoreAll()
    {
        foreach (var (idx, origIcon) in _originalIcons)
        {
            SetItemImage(idx, origIcon);
        }

        // Destroy all cached rotated icons
        foreach (var frames in _rotationCache.Values)
        {
            foreach (var (angle, hIcon) in frames)
            {
                if (angle != 0 && hIcon != IntPtr.Zero)
                {
                    NativeMethods.DestroyIcon(hIcon);
                }
            }
        }

        _rotationCache.Clear();
        _originalIcons.Clear();
        _currentAngles.Clear();
    }

    // ── Private ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Get the original HICON for a ListView item from the ImageList.
    /// </summary>
    private IntPtr GetOriginalHIcon(int idx)
    {
        if (_imageList == IntPtr.Zero) return IntPtr.Zero;

        try
        {
            // We need to get the image index from the LVITEM
            // LVITEM structure for cross-process read
            int lvitemSize = 40; // sizeof(LVITEM) on x64
            IntPtr mem = NativeMethods.VirtualAllocEx(_process, IntPtr.Zero, (IntPtr)lvitemSize,
                NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE, NativeMethods.PAGE_READWRITE);
            if (mem == IntPtr.Zero) return IntPtr.Zero;

            try
            {
                // Write LVITEM with LVIF_IMAGE mask
                var lvitem = new byte[lvitemSize];
                // mask = LVIF_IMAGE (offset 0, 4 bytes)
                BitConverter.GetBytes(NativeMethods.LVIF_IMAGE).CopyTo(lvitem, 0);
                // iItem = idx (offset 4, 4 bytes)
                BitConverter.GetBytes(idx).CopyTo(lvitem, 4);
                // iSubItem = 0 (offset 8, 4 bytes)
                BitConverter.GetBytes(0).CopyTo(lvitem, 8);

                // Write to remote process
                NativeMethods.WriteProcessMemory(_process, mem, lvitem, (IntPtr)lvitemSize, out _);

                // Send LVM_GETITEM
                NativeMethods.SendMessage(_listview, NativeMethods.LVM_GETITEM, IntPtr.Zero, mem);

                // Read back
                var result = new byte[lvitemSize];
                NativeMethods.ReadProcessMemory(_process, mem, result, (IntPtr)lvitemSize, out _);

                // iImage is at offset 24 (after mask, iItem, iSubItem, state, stateMask, pszText, cchTextMax)
                int imageIndex = BitConverter.ToInt32(result, 24);

                if (imageIndex < 0) return IntPtr.Zero;

                // Get HICON from ImageList
                IntPtr hIcon = NativeMethods.ImageList_GetIcon(_imageList, imageIndex, 0x00000001); // ILD_TRANSPARENT
                return hIcon;
            }
            finally
            {
                NativeMethods.VirtualFreeEx(_process, mem, IntPtr.Zero, NativeMethods.MEM_RELEASE);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"GetOriginalHIcon({idx}) failed: {ex.Message}");
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// Create a rotated copy of an HICON at the specified angle.
    /// </summary>
    private IntPtr CreateRotatedIcon(IntPtr originalIcon, int angleDegrees)
    {
        try
        {
            // Convert HICON to Bitmap
            using var bmp = Icon.FromHandle(originalIcon).ToBitmap();
            int size = Math.Max(bmp.Width, bmp.Height);
            // Add padding for rotation
            int paddedSize = (int)(size * 1.5);
            if (paddedSize < 2) paddedSize = 2;

            using var rotated = new Bitmap(paddedSize, paddedSize, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(rotated))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                g.TranslateTransform(paddedSize / 2f, paddedSize / 2f);
                g.RotateTransform(angleDegrees);
                g.TranslateTransform(-bmp.Width / 2f, -bmp.Height / 2f);
                g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
            }

            // Convert back to HICON
            IntPtr hIcon = rotated.GetHicon();
            return hIcon;
        }
        catch (Exception ex)
        {
            Log.Warn($"CreateRotatedIcon({angleDegrees}°) failed: {ex.Message}");
            return IntPtr.Zero;
        }
    }

    /// <summary>
    /// Set the image index for a ListView item via LVM_SETITEM.
    /// Since we can't easily add to the remote ImageList, we use a different approach:
    /// We update the LVITEM.iImage field through cross-process memory.
    /// </summary>
    private void SetItemImage(int idx, IntPtr hIcon)
    {
        // Actually, changing HICON in the ImageList is complex cross-process.
        // A simpler approach: use LVM_SETITEM to change the image index.
        // But we'd need to add our rotated icons to the ImageList first.
        //
        // For now, this is a STUB that will be completed with the ImageList approach.
        // The position-based rotation (small orbit) works without this.
        Log.Info($"SetItemImage({idx}, 0x{hIcon:X8}) - stub");
    }

    public void Dispose()
    {
        RestoreAll();
    }
}
