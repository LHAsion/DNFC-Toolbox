using System;
using System.Collections.Generic;
using System.Threading;

namespace Dnfclf
{
    internal static class RepeaterChatRecoveryTests
    {
        private sealed class MutableState
        {
            public RepeaterForegroundState Value;
        }

        private sealed class FakeInputSink : IRepeaterInputSink
        {
            private readonly object gate = new object();
            private int pulses;
            private int downs;
            private int ups;

            public int Pulses
            {
                get { lock (gate) return pulses; }
            }

            public int Downs
            {
                get { lock (gate) return downs; }
            }

            public int Ups
            {
                get { lock (gate) return ups; }
            }

            public int Activity
            {
                get { lock (gate) return pulses + downs; }
            }

            public bool SendUp(KeySpec key)
            {
                lock (gate) ups++;
                return true;
            }

            public bool SendDown(KeySpec key)
            {
                lock (gate) downs++;
                return true;
            }

            public bool SendPulse(KeySpec key)
            {
                lock (gate) pulses++;
                return true;
            }
        }

        private static void Require(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(
                    "Repeater recovery test failed: " + message);
        }

        private static bool WaitUntil(Func<bool> condition, int timeoutMs)
        {
            int started = Environment.TickCount;
            while (unchecked(Environment.TickCount - started) < timeoutMs)
            {
                if (condition())
                    return true;
                Thread.Sleep(10);
            }
            return condition();
        }

        private static RepeaterEngine CreateEngine(
            MutableState state,
            FakeInputSink sink)
        {
            RepeaterEngine engine = new RepeaterEngine(
                delegate { return state.Value; },
                sink);
            engine.Initialize();
            Require(engine.GetStatus().InputReady, "input listener is not ready");
            BindingConfig binding = new BindingConfig();
            binding.KeyCode = "KeyX";
            binding.IntervalMs = 10;
            engine.UpdateBindings(new BindingConfig[] { binding });
            Require(engine.SetEnabled(true), "engine could not be enabled");
            return engine;
        }

        private static void PressX(RepeaterEngine engine, bool down)
        {
            engine.OnPhysicalKey(0x58, 0x2D, false, down);
        }

        private static void HeldKeyResumesAfterChatCloses()
        {
            MutableState state = new MutableState();
            state.Value = RepeaterForegroundState.Gameplay;
            FakeInputSink sink = new FakeInputSink();
            using (RepeaterEngine engine = CreateEngine(state, sink))
            {
                PressX(engine, true);
                Require(
                    WaitUntil(delegate { return sink.Activity > 0; }, 800),
                    "gameplay hold did not start repeater");

                state.Value = RepeaterForegroundState.Chat;
                Thread.Sleep(120);
                int beforeClose = sink.Activity;

                state.Value = RepeaterForegroundState.Gameplay;
                Require(
                    WaitUntil(delegate { return sink.Activity > beforeClose; }, 700),
                    "held key did not resume after chat input closed");
                Require(
                    engine.GetStatus().Enabled,
                    "chat pause disabled the repeater master switch");
            }
        }

        private static void KeyPressedInChatDoesNotArmRepeater()
        {
            MutableState state = new MutableState();
            state.Value = RepeaterForegroundState.Chat;
            FakeInputSink sink = new FakeInputSink();
            using (RepeaterEngine engine = CreateEngine(state, sink))
            {
                PressX(engine, true);
                Thread.Sleep(80);
                PressX(engine, false);
                state.Value = RepeaterForegroundState.Gameplay;
                Thread.Sleep(500);
                Require(
                    sink.Activity == 0,
                    "key typed in chat armed repeater after chat closed");
            }
        }

        private static void LeavingGameClearsHeldKey()
        {
            MutableState state = new MutableState();
            state.Value = RepeaterForegroundState.Gameplay;
            FakeInputSink sink = new FakeInputSink();
            using (RepeaterEngine engine = CreateEngine(state, sink))
            {
                PressX(engine, true);
                Require(
                    WaitUntil(delegate { return sink.Activity > 0; }, 800),
                    "gameplay hold did not start repeater");
                state.Value = RepeaterForegroundState.Other;
                Thread.Sleep(120);
                int beforeReturn = sink.Activity;
                state.Value = RepeaterForegroundState.Gameplay;
                Thread.Sleep(500);
                Require(
                    sink.Activity == beforeReturn,
                    "key held in another application resumed after returning");
            }
        }

        [STAThread]
        private static int Main()
        {
            try
            {
                HeldKeyResumesAfterChatCloses();
                KeyPressedInChatDoesNotArmRepeater();
                LeavingGameClearsHeldKey();
                Console.WriteLine("REPEATER_RECOVERY_OK");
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
