namespace ExilePulse2.Core.Services;

public sealed class HotkeyRepeatGuard
{
    private readonly object _sync = new();
    private readonly Dictionary<int, DateTime> _pressedKeysUtc = new();
    private readonly TimeSpan _stalePressTimeout;

    public HotkeyRepeatGuard(TimeSpan? stalePressTimeout = null)
    {
        _stalePressTimeout = stalePressTimeout ?? TimeSpan.FromMilliseconds(2000);
    }

    public bool TryBeginPress(int vk, bool isKeyDown, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        lock (_sync)
        {
            if (!isKeyDown)
            {
                _pressedKeysUtc.Remove(vk);
                return false;
            }

            if (_pressedKeysUtc.TryGetValue(vk, out var pressedAt) &&
                now - pressedAt < _stalePressTimeout)
            {
                return false;
            }

            _pressedKeysUtc[vk] = now;
            return true;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _pressedKeysUtc.Clear();
        }
    }
}

public readonly record struct ClipboardCopyPlan(
    bool InjectCtrlDown,
    bool InjectCtrlUp,
    bool ReleaseAlt,
    bool ReleaseShift)
{
    public static ClipboardCopyPlan Create(
        bool physicalCtrlHeld,
        bool physicalAltHeld = false,
        bool physicalShiftHeld = false)
    {
        return new ClipboardCopyPlan(
            InjectCtrlDown: !physicalCtrlHeld,
            InjectCtrlUp: !physicalCtrlHeld,
            ReleaseAlt: physicalAltHeld,
            ReleaseShift: physicalShiftHeld);
    }
}
