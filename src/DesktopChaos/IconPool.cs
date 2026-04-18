namespace DesktopChaos;

using System;
using System.Collections.Generic;

/// <summary>
/// Manages which icons are currently "active" in the chaos.
/// Instead of affecting ALL icons at once (expensive + visually overwhelming),
/// we pick a random subset (10-20%) and rotate the pool every few seconds.
/// 
/// This also makes the chaos feel more organic — different icons
/// misbehave at different times.
/// </summary>
public sealed class IconPool
{
    private readonly List<int> _allIndices = [];
    private HashSet<int> _activeIndices = [];
    
    private double _poolFraction = 0.15; // 15% of icons
    private double _rotateInterval = 5.0; // seconds
    private double _timeSinceRotation;
    private Random _rng = new();

    /// <summary>Current set of active icon indices</summary>
    public HashSet<int> ActiveIndices => _activeIndices;

    /// <summary>Fraction of icons to include in each pool (0.0-1.0)</summary>
    public double PoolFraction
    {
        get => _poolFraction;
        set => _poolFraction = Math.Clamp(value, 0.05, 1.0);
    }

    /// <summary>Seconds between pool rotations</summary>
    public double RotateInterval
    {
        get => _rotateInterval;
        set => _rotateInterval = Math.Clamp(value, 2.0, 30.0);
    }

    /// <summary>Initialize with the full set of icon indices</summary>
    public void Initialize(Dictionary<int, POINT> allPositions)
    {
        _allIndices.Clear();
        _allIndices.AddRange(allPositions.Keys);
        RotatePool();
    }

    /// <summary>
    /// Call each frame with delta time. Returns true if the pool was rotated.
    /// </summary>
    public bool Update(double dt)
    {
        _timeSinceRotation += dt;
        if (_timeSinceRotation >= _rotateInterval)
        {
            _timeSinceRotation = 0;
            RotatePool();
            return true;
        }
        return false;
    }

    /// <summary>
    /// Pick a new random subset of icons.
    /// Guarantees some overlap with the previous pool for visual continuity.
    /// </summary>
    public void RotatePool()
    {
        if (_allIndices.Count == 0) return;

        int poolSize = Math.Max(1, (int)(_allIndices.Count * _poolFraction));
        var newPool = new HashSet<int>();

        // Keep ~30% of the old pool for continuity
        int keepCount = Math.Max(0, (int)(poolSize * 0.3));
        if (_activeIndices.Count > 0)
        {
            var oldList = new List<int>(_activeIndices);
            for (int i = 0; i < keepCount && i < oldList.Count; i++)
            {
                int pick = _rng.Next(oldList.Count);
                newPool.Add(oldList[pick]);
                oldList.RemoveAt(pick);
            }
        }

        // Fill the rest with new random icons
        var available = new List<int>(_allIndices);
        available.RemoveAll(i => newPool.Contains(i));
        while (newPool.Count < poolSize && available.Count > 0)
        {
            int pick = _rng.Next(available.Count);
            newPool.Add(available[pick]);
            available.RemoveAt(pick);
        }

        _activeIndices = newPool;
    }

    /// <summary>Check if an icon is in the current active pool</summary>
    public bool IsActive(int idx) => _activeIndices.Contains(idx);

    /// <summary>Force include all icons (100% mode)</summary>
    public void ActivateAll()
    {
        _activeIndices = new HashSet<int>(_allIndices);
    }
}
