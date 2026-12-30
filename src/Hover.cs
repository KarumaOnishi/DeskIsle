namespace DeskIsle;

class Hover(bool pinned)
{
    public bool Open { get; private set; } = pinned;
    public bool Fixed { get; private set; } = pinned;
    public long? Due
    {
        get; private set;
    }
    bool blocked;
    public void Update(long now, bool inside, bool busy)
    {
        if (!inside)
            blocked = false;
        bool pending = Open ? !inside && !Fixed && !busy : inside && !blocked;
        if (!pending)
        {
            Due = null;
            return;
        }
        Due ??= now + (Open ? 180 : 80);
        if (now >= Due)
        {
            Open = !Open;
            Due = null;
        }
    }
    public void Expand()
    {
        Open = true;
        Due = null;
        blocked = false;
    }
    public void Close()
    {
        Open = false;
        Due = null;
        blocked = true;
    }
    public bool Toggle()
    {
        if (!Open)
            return false;
        Fixed = !Fixed;
        Due = null;
        return true;
    }
}
