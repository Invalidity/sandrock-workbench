using System;
using System.Collections;
using Pathea.InfoTip;
using Pathea.ActorNs;
using Pathea.FrameworkNs;
using Pathea.SummaryNs;
using SandrockWorkbench.Ui;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SandrockWorkbench;

internal sealed class Host : MonoBehaviour
{
    public static Host Self { get; private set; }
    public Menu Menu { get; private set; }

    private Actor lastActor;
    private Guid? lastCharacter;
    public QuickBar QuickBar { get; private set; }

    private void Awake() => Self = this;

    private void Start()
    {
        QuickBar = QuickBar.Create(transform);
        string player = Plugin.AutoTestPlayer.Value.Trim();
        if (player.Length > 0) StartCoroutine(new DevTest(this, player).Run());
    }

    private void Update()
    {
        if (Menu.CapturingKey) return;
        if (Input.GetKeyDown(Plugin.MenuKey.Value) && !IsTyping(Plugin.MenuKey.Value)) Toggle();
        else if (Menu != null && Menu.Open && Input.GetKeyDown(KeyCode.Escape)) Menu.Close();
        else if (Menu == null || !Menu.Open) Hotkeys.Update();
    }

    private void OnApplicationFocus(bool focus) => Pause.FocusChanged();

    private bool warned;

    private void LateUpdate()
    {
        Pause.Update(Menu != null && Menu.Open);
        if (!Game.InGame || Game.Loading) return;
        if (Game.Actor != lastActor)
        {
            // Each loaded save builds a new player, and spots or people from
            // the last one mean nothing here.
            if (lastActor == null && !warned)
            {
                warned = true;
                if (Compatibility.Warning(Pathea.Version.GetDetailString()) is string warning) Module<InfoTipMgr>.Self.SendSimpleTip(warning);
            }
            lastActor = Game.Actor;
            Travel.BackStack.Clear();
            // Cheats meant for one character must not follow into another's save.
            var character = Module<SummaryModule>.Self.curPlayerIdentity.guid;
            if (lastCharacter != character)
            {
                if (lastCharacter.HasValue) Features.AllOff();
                lastCharacter = character;
                Features.Recall(character);
            }
        }
        Features.TickAll();
    }

    // A letter or digit bound as the menu key must not close the menu while it
    // is being typed into a text box, the menu's or the game's.
    public static bool IsTyping(KeyCode key)
    {
        bool prints = key >= KeyCode.Space && key <= KeyCode.Z || key >= KeyCode.Keypad0 && key <= KeyCode.KeypadEquals;
        var box = prints && EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        if (box == null) return false;
        return box.TryGetComponent<TMP_InputField>(out var tmp) && tmp.isFocused || box.TryGetComponent<InputField>(out var old) && old.isFocused;
    }

    private void Toggle()
    {
        Menu ??= Menu.Create(transform);
        if (Menu.Open) Menu.Close();
        else Menu.Show();
    }

    // The window takes its colours when it is built.
    public void Restyle()
    {
        Menu.Close();
        Destroy(Menu.gameObject);
        Menu = Menu.Create(transform);
        Destroy(QuickBar.gameObject);
        QuickBar = QuickBar.Create(transform);
        Menu.ShowSection("Settings");
        Menu.Show();
    }

    // For actions that open one of the game's own windows: the menu has to give
    // input back a frame before the game window asks for it.
    public void CloseThen(Action open) => StartCoroutine(CloseThenRun(open));

    private IEnumerator CloseThenRun(Action open)
    {
        if (Menu != null && Menu.Open) Menu.Close();
        yield return null;
        open();
    }

    public void OpenForTest()
    {
        Menu ??= Menu.Create(transform);
        if (!Menu.Open) Menu.Show();
    }
}
