using System;
using System.Text;
using UnityEngine;

namespace RouletteDeluxe
{
    public sealed partial class RouletteGame
    {
        // Read-only algorithm-card link probe. It never sends gameplay, meter-write,
        // debit or settlement commands: cmd 54 is the legacy IDEA version query and
        // 40001 is only observed as an inbound input-state event.
        private static bool ballySboxProbe54Registered;
        private static bool ballySboxProbe40001Registered;
        private static bool ballySboxProbeLastWrite;
        private static bool ballySboxProbeLastConnected;
        private static bool ballySboxProbeVerdictLogged;
        private static int ballySboxProbeAttempts;
        private static int ballySboxProbe54Replies;
        private static int ballySboxProbe40001Replies;
        private static float ballySboxProbeNextSendAt;
        private static float ballySboxProbeNextStatusAt;
        private static string ballySboxProbeVersion = "";

        private static void BallySboxProbe54Reply(Hal.SBoxPacket packet)
        {
            if (packet == null) return;
            ballySboxProbe54Replies++;
            StringBuilder version = new StringBuilder();
            if (packet.data != null)
            {
                for (int i = 0; i < packet.data.Length; ++i)
                {
                    int ch = packet.data[i];
                    if (ch > 0 && ch < 127) version.Append((char)ch);
                }
            }
            ballySboxProbeVersion = version.ToString();
            Debug.Log("ROULETTE_SBOX_PROBE_RX: cmd=" + packet.cmd +
                " source=" + packet.source + " target=" + packet.target +
                " dataLen=" + (packet.data == null ? 0 : packet.data.Length) +
                " version=" + ballySboxProbeVersion);
            BallySboxBackendMarkDataChanged();
        }

        internal static void BallySboxProbe40001Received(Hal.SBoxPacket packet)
        {
            if (packet == null) return;
            ballySboxProbe40001Replies++;
            if (ballySboxProbe40001Replies <= 3 || ballySboxProbe40001Replies % 100 == 0)
                Debug.Log("ROULETTE_SBOX_PROBE_RX: cmd=40001 source=" + packet.source +
                    " target=" + packet.target + " dataLen=" +
                    (packet.data == null ? 0 : packet.data.Length) +
                    " total40001=" + ballySboxProbe40001Replies);
        }

        private static bool BallySboxProbeReadConnected()
        {
            if (Application.isEditor) return false;
            try { return Hal.SBoxIOStream.Connected(); }
            catch (Exception e)
            {
                Debug.LogWarning("ROULETTE_SBOX_PROBE: sandboxConnected exception=" + e.GetType().Name + ":" + e.Message);
                return false;
            }
        }

        private static ulong BallySboxProbeInState()
        {
            try { return SBoxApi.SBoxSandbox.SwitchInState(); }
            catch { return 0UL; }
        }

        private void TickBallySboxProbe()
        {
            if (Application.isEditor) return;
            // In SBoxDevSkip mode RouletteAndroidBoard/legacy SBox.Update do not poll
            // sandboxRead, so responses would otherwise remain unobserved in the queue.
            if (SBoxDevSkip.Enabled)
            {
                try { Hal.SBoxIOStream.Dispatch(); }
                catch (Exception e)
                {
                    Debug.LogWarning("ROULETTE_SBOX_PROBE_DISPATCH_EXCEPTION: " + e.GetType().Name + ":" + e.Message);
                }
            }
            // In the normal hardware path SBoxIdea/Load already own cmd 54 and
            // SBox.Update dispatches replies. Do not compete for that listener.
            if (!BallyCardChannelRules.BackendOwnsLegacyListeners(SBoxDevSkip.Enabled)) return;
            float now = Time.unscaledTime;
            if (now < ballySboxProbeNextSendAt && now < ballySboxProbeNextStatusAt) return;

            if (now >= ballySboxProbeNextStatusAt)
            {
                ballySboxProbeNextStatusAt = now + 2f;
                bool connected = BallySboxProbeReadConnected();
                ballySboxProbeLastConnected = connected;
                if (ballySboxProbeAttempts > 0)
                {
                    Debug.Log("ROULETTE_SBOX_PROBE_STATUS: devSkip=" + SBoxDevSkip.Enabled +
                        " connected=" + connected +
                        " attempts=" + ballySboxProbeAttempts +
                        " lastWrite=" + ballySboxProbeLastWrite +
                        " rx54=" + ballySboxProbe54Replies +
                        " rx40001=" + ballySboxProbe40001Replies +
                        " inState=" + BallySboxProbeInState() +
                        " reply54=" + (string.IsNullOrEmpty(ballySboxProbeVersion) ? "none" : ballySboxProbeVersion));
                }
            }

            if (ballySboxProbeAttempts >= 3) return;
            if (now < ballySboxProbeNextSendAt) return;
            ballySboxProbeNextSendAt = now + 6f;

            BallyCardChannelRules.EnsureLegacyListener(SBoxDevSkip.Enabled, ref ballySboxProbe54Registered,
                () => Hal.SBoxIOEvent.TryAddListener(BallyCardSnapshotRules.VersionCommand, BallySboxProbe54Reply));
            // 40001 is already owned by RouletteGame.CabinetInputPacket (or the legacy
            // SBoxSandbox callback), so count it from that callback / SwitchInState.

            bool connectedBefore = BallySboxProbeReadConnected();
            ballySboxProbeLastConnected = connectedBefore;
            bool ok = false;
            try
            {
                var query = new Hal.SBoxPacket(54, 1, 2, 1);
                query.data[0] = 0;
                ok = Hal.SBoxIOStream.Write(query);
            }
            catch (Exception e)
            {
                Debug.LogWarning("ROULETTE_SBOX_PROBE_TX_EXCEPTION: cmd=54 " + e.GetType().Name + ":" + e.Message);
            }
            ballySboxProbeLastWrite = ok;
            ballySboxProbeAttempts++;
            Debug.Log("ROULETTE_SBOX_PROBE_TX: cmd=54 source=1 target=2 writeResult=" + ok +
                " connected=" + connectedBefore +
                " devSkip=" + SBoxDevSkip.Enabled +
                " listener54=" + ballySboxProbe54Registered +
                " listener40001=" + ballySboxProbe40001Registered +
                " attempt=" + ballySboxProbeAttempts);

            if (ballySboxProbeAttempts >= 3 && !ballySboxProbeVerdictLogged)
            {
                ballySboxProbeVerdictLogged = true;
                bool anyReply = ballySboxProbe54Replies > 0 || ballySboxProbe40001Replies > 0 || BallySboxProbeInState() != 0UL;
                Debug.Log("ROULETTE_SBOX_PROBE_RESULT: " + (anyReply ? "CARD_RESPONDED" : "NO_RESPONSE_OBSERVED") +
                    " devSkip=" + SBoxDevSkip.Enabled +
                    " connected=" + ballySboxProbeLastConnected +
                    " tx54Attempts=" + ballySboxProbeAttempts +
                    " writeResult=" + ballySboxProbeLastWrite +
                    " rx54=" + ballySboxProbe54Replies +
                    " rx40001=" + ballySboxProbe40001Replies +
                    " inState=" + BallySboxProbeInState());
            }
        }
    }
}
