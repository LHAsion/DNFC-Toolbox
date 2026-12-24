using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Dnfclf
{
    internal static class SmokeTests
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("Smoke test failed: " + message);
        }

        private static void CollectButtonTexts(
            Control parent,
            List<string> texts)
        {
            foreach (Control child in parent.Controls)
            {
                Button button = child as Button;
                if (button != null)
                    texts.Add(button.Text);
                CollectButtonTexts(child, texts);
            }
        }

        [STAThread]
        private static int Main()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DNFCLF_DATA_DIR")))
                {
                    Environment.SetEnvironmentVariable(
                        "DNFCLF_DATA_DIR",
                        System.IO.Path.Combine(
                            AppDomain.CurrentDomain.BaseDirectory, "smoke-data"));
                }
                KeySpec x;
                Require(KeyCatalog.TryGet("KeyX", out x), "KeyX is missing");
                Require(x.Vk == 0x58 && x.Scan == 0x2d && !x.Extended, "KeyX mapping");
                KeySpec f12 = KeyCatalog.FromWinFormsKey(Keys.F12);
                Require(f12 != null && f12.Code == "F12", "F12 capture");
                KeySpec f11;
                Require(KeyCatalog.TryGet("F11", out f11) &&
                    f11.Vk == 0x7a && f11.Scan == 0x57 && !f11.Extended,
                    "F11 repeater toggle mapping");
                Require(RepeaterForegroundGuard.IsDnfProcessName("DNFC") &&
                    RepeaterForegroundGuard.IsDnfProcessName("DNFC.exe") &&
                    !RepeaterForegroundGuard.IsDnfProcessName("chrome"),
                    "repeater only targets DNFC foreground process");
                Require(RepeaterEngine.RepeatHoldDelayMilliseconds >= 150.0,
                    "repeater hold delay suppresses normal text typing");
                Require(NativeInput.InputStructSizeForDiagnostics == 40, "x64 INPUT size");

                AppConfig defaults = AppSettings.Normalize(null);
                Require(defaults.DpsHotkeyKeyCode == AppSettings.DefaultDpsHotkeyCode,
                    "default DPS hotkey");
                Require(defaults.DpsHotkeyKeyCode == "F12", "default DPS hotkey is F12");
                Require(AppSettings.DefaultRepeaterHotkeyCode == "F11",
                    "default repeater toggle hotkey is F11");
                Require(defaults.Enabled,
                    "new repeater configuration defaults to enabled");

                AppSettings startupSettings = new AppSettings();
                Require(startupSettings.Current.Enabled,
                    "application startup defaults repeater to enabled");
                startupSettings.Current.Enabled = false;
                startupSettings.Save();
                AppSettings reopenedSettings = new AppSettings();
                Require(reopenedSettings.Current.Enabled,
                    "reopened application ignores disabled state from previous exit");

                AppConfig raw = new AppConfig();
                raw.Bindings = new List<BindingConfig>();
                BindingConfig x1 = new BindingConfig();
                x1.KeyCode = "KeyX";
                x1.IntervalMs = 0;
                BindingConfig x2 = new BindingConfig();
                x2.KeyCode = "KeyX";
                x2.IntervalMs = 50;
                BindingConfig f1 = new BindingConfig();
                f1.KeyCode = "F1";
                f1.IntervalMs = 5000;
                BindingConfig f12Binding = new BindingConfig();
                f12Binding.KeyCode = "F12";
                f12Binding.IntervalMs = 10;
                BindingConfig f11Binding = new BindingConfig();
                f11Binding.KeyCode = "F11";
                f11Binding.IntervalMs = 10;
                raw.Bindings.Add(x1);
                raw.Bindings.Add(x2);
                raw.Bindings.Add(f1);
                raw.Bindings.Add(f12Binding);
                raw.Bindings.Add(f11Binding);
                AppConfig clean = AppSettings.Normalize(raw);
                Require(clean.Bindings.Count == 2, "duplicate binding cleanup");
                Require(clean.Bindings[0].IntervalMs == 1, "minimum interval clamp");
                Require(clean.Bindings[1].IntervalMs == 1000, "maximum interval clamp");
                Require(clean.DpsHotkeyKeyCode == "F12", "legacy settings receive F12");
                for (int i = 0; i < clean.Bindings.Count; i++)
                {
                    Require(clean.Bindings[i].KeyCode != "F12",
                        "F12 is reserved for closing DPS");
                    Require(clean.Bindings[i].KeyCode != "F11",
                        "F11 is reserved for toggling repeater");
                }

                DpsState disabled = DpsState.Disabled(null);
                Require(!disabled.ok && disabled.status == "disabled", "disabled DPS state");
                Require(disabled.message.Contains("F12") &&
                    disabled.message.Contains("开启 DPS"), "disabled DPS recovery hint");
                Require(!DpsModePolicy.IsDungeonActive(disabled),
                    "disabled DPS is not dungeon-active");
                Require(!DpsModePolicy.IsDungeonActive(DpsState.Waiting(null)),
                    "offline waiting DPS is not dungeon-active");

                string townSample =
                    "{\"ok\":true,\"status\":\"waiting\",\"timerState\":\"idle\"," +
                    "\"totalDamage\":0,\"monsterCount\":1,\"hasMonsters\":true," +
                    "\"roomStateKnown\":true,\"players\":[{\"index\":0,\"name\":\"A\"}]}";
                DpsState town = DpsBackendClient.ParseForDiagnostics(townSample);
                Require(town.ok && town.status == "waiting", "town state parse");
                Require(!DpsModePolicy.IsDungeonActive(town),
                    "town waiting state auto-closes DPS");

                string sample =
                    "{\"ok\":true,\"status\":\"active\",\"pid\":42,\"monsterCount\":3," +
                    "\"hasMonsters\":true,\"roomStateKnown\":true,\"timerState\":\"running\"," +
                    "\"totalDamage\":1500,\"trackedDamage\":1200,\"elapsedSec\":2.5,\"dps\":480.5," +
                    "\"players\":[{\"index\":0,\"name\":\"A\",\"isSelf\":true,\"totalDamage\":1000," +
                    "\"maxDamage\":500,\"maxCombo\":12,\"monsterKillCount\":2}," +
                    "{\"index\":1,\"name\":\"B\",\"totalDamage\":500}]}";
                DpsState parsed = DpsBackendClient.ParseForDiagnostics(sample);
                Require(parsed.ok && parsed.players.Count == 2, "DPS state parse");
                Require(parsed.processId == 42, "backend pid alias mapping");
                Require(parsed.players[0].isSelf && parsed.players[1].totalDamage == 500,
                    "DPS player mapping");
                Require(Math.Abs(parsed.dps - 480.5) < 0.001, "DPS numeric mapping");
                Require(DpsModePolicy.IsDungeonActive(parsed),
                    "active dungeon state auto-opens DPS");
                Require(!parsed.roomStateKnown && !parsed.hasMonsters &&
                    parsed.monsterCount == 0, "room monster data suppressed");

                System.Drawing.Rectangle referenceViewport =
                    new System.Drawing.Rectangle(100, 50, 1920, 1080);
                Require(DpsPlacementPolicy.Resolve(
                        referenceViewport, new System.Drawing.Size(310, 200)) ==
                    new System.Drawing.Point(106, 266),
                    "DPS placement uses game top-left and resolution percentages");
                Require(DpsPlacementPolicy.Resolve(
                        new System.Drawing.Rectangle(0, 0, 2560, 1440),
                        new System.Drawing.Size(310, 200)) ==
                    new System.Drawing.Point(8, 288),
                    "DPS placement scales with game resolution");
                Require(DpsPlacementPolicy.Clamp(
                        new System.Drawing.Point(4000, 4000),
                        referenceViewport,
                        new System.Drawing.Size(310, 200)) ==
                    new System.Drawing.Point(1710, 930),
                    "DPS placement remains inside game viewport");

                using (DpsOverlayForm overlay = new DpsOverlayForm())
                {
                    Require(overlay.ClientSize == new System.Drawing.Size(310, 200),
                        "overlay fixed size");
                    overlay.CreateControl();
                    overlay.UpdateGameViewport(referenceViewport);
                    Require(overlay.Location == new System.Drawing.Point(106, 266),
                        "overlay anchors inside game viewport");
                    overlay.UpdateGameViewport(
                        new System.Drawing.Rectangle(0, 0, 2560, 1440));
                    Require(overlay.Location == new System.Drawing.Point(8, 288),
                        "overlay follows game resolution changes");
                    overlay.Location = new System.Drawing.Point(123, 234);
                    SendMessage(overlay.Handle, 0x007e, IntPtr.Zero, IntPtr.Zero);
                    Require(overlay.Location == new System.Drawing.Point(8, 288),
                        "overlay position restored after display change");
                    Require(overlay.ClientSize == new System.Drawing.Size(310, 200),
                        "overlay size restored after display change");
                    overlay.UpdateState(parsed);
                    using (System.Drawing.Bitmap bitmap = new System.Drawing.Bitmap(
                        overlay.Width, overlay.Height))
                        overlay.DrawToBitmap(bitmap, new System.Drawing.Rectangle(
                            0, 0, bitmap.Width, bitmap.Height));
                }

                using (CloseChoiceDialog closeDialog = new CloseChoiceDialog())
                {
                    List<string> choiceTexts = new List<string>();
                    CollectButtonTexts(closeDialog, choiceTexts);
                    Require(choiceTexts.Count == 2,
                        "close prompt has two choices");
                    Require(choiceTexts.Contains("1. 退出软件"),
                        "close prompt exit choice");
                    Require(choiceTexts.Contains("2. 最小化到小图标"),
                        "close prompt tray choice");
                    Require(closeDialog.Choice == CloseChoice.Cancel,
                        "close prompt defaults to cancel");
                }

                using (RepeaterEngine engine = new RepeaterEngine())
                {
                    engine.Initialize();
                    RepeaterStatus status = engine.GetStatus();
                    Require(status.InputReady, "keyboard input listener");
                    Require(!status.Enabled, "repeater default disabled");
                    engine.UpdateBindings(clean.Bindings);
                    Require(engine.SetEnabled(true), "repeater enable");
                    Require(engine.GetStatus().Enabled, "repeater enabled state");
                    engine.SetEnabled(false);
                    Require(!engine.GetStatus().Enabled, "repeater disable");
                }

                using (DpsBackendClient client = new DpsBackendClient())
                {
                    string error;
                    byte[] backendBytes = System.IO.File.ReadAllBytes(client.BackendPath);
                    int disabledReadOffset = -1;
                    for (int i = 0; i <= backendBytes.Length - 15; i++)
                    {
                        if (backendBytes[i] == 0x02 &&
                            backendBytes[i + 1] == 0x17 &&
                            backendBytes[i + 2] == 0x7D &&
                            backendBytes[i + 7] == 0x02 &&
                            backendBytes[i + 8] == 0x17 &&
                            backendBytes[i + 9] == 0x7D &&
                            backendBytes[i + 14] == 0x2A)
                        {
                            disabledReadOffset = i;
                            break;
                        }
                    }
                    Require(disabledReadOffset >= 0,
                        "backend monster-list read guard is missing");
                    Require(client.EnsureStarted(out error), "backend start: " + error);
                    DpsState state = null;
                    bool reachable = false;
                    for (int i = 0; i < 12 && !reachable; i++)
                    {
                        System.Threading.Thread.Sleep(150);
                        reachable = client.TryGetState(700, out state, out error);
                    }
                    Require(reachable && state != null, "backend HTTP state: " + error);

                    Require(client.Stop(out error), "backend stop: " + error);
                    using (DpsBackendClient stopped = new DpsBackendClient())
                    {
                        DpsState stoppedState;
                        string stoppedError;
                        Require(!stopped.TryGetState(250, out stoppedState, out stoppedError),
                            "backend remains reachable after Stop");
                    }

                    client.Enable();
                    Require(client.EnsureStarted(out error), "backend restart after Enable: " + error);
                    reachable = false;
                    state = null;
                    for (int i = 0; i < 20 && !reachable; i++)
                    {
                        System.Threading.Thread.Sleep(150);
                        reachable = client.TryGetState(700, out state, out error);
                    }
                    Require(reachable && state != null,
                        "backend HTTP state after restart: " + error);

                    Require(client.Stop(out error), "backend final stop: " + error);
                }

                System.Threading.Thread.Sleep(900);
                DpsState after;
                string afterError;
                using (DpsBackendClient verify = new DpsBackendClient())
                    Require(!verify.TryGetState(250, out after, out afterError),
                        "owned backend shutdown");

                Console.WriteLine("SMOKE_OK");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                return 1;
            }
        }
    }
}
