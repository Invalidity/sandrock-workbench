using Pathea;
using Pathea.FrameworkNs;
using Pathea.InputSolution;
using Pathea.UISystemV2.UI;

namespace SandrockWorkbench;

// While the menu is open this sits on top of the game's input receiver stack,
// the same way the game's own panels take input. The player's action sets
// then have no receiver, so movement, camera and game hotkeys stop, while
// Unity's event system still drives the menu. The cursor is requested through
// the game's own show list so closing restores whatever state it had.
internal sealed class InputCapture : IInputReceiver
{
    private const int Priority = 10000;
    public bool Held { get; private set; }
    private StateType? hiddenBy;

    public void Hold(bool cursor = true)
    {
        if (Held) return;
        Module<InputModule>.Self.Mgr.AddSpecialReceiver(this, Priority);
        Held = true;
        if (!cursor) return;
        Singleton<MouseStateAccessor>.Instance.AddShow(this);
        // Sandfishing and a few other screens use the mouse but hide the cursor.
        var mouse = UISystemMgr.Instance.UIMouseMgr;
        hiddenBy = mouse.onlyHideMouseView ? UISystemMgr.Instance.CurStateType : (StateType?)null;
        if (hiddenBy != null) mouse.SetMouseOnlyHideView(false);
    }

    public void Release()
    {
        if (!Held) return;
        Module<InputModule>.Self.Mgr.RemoveSpecialReceiver(this);
        Singleton<MouseStateAccessor>.Instance.RemoveShow(this);
        if (hiddenBy == UISystemMgr.Instance.CurStateType) UISystemMgr.Instance.UIMouseMgr.SetMouseOnlyHideView(true);
        hiddenBy = null;
        Held = false;
    }

    public void UpdateKeyMouse() { }
    public void UpdateJoystick() { }
    public void OnReceiverActiveChange(bool active) { }
}
