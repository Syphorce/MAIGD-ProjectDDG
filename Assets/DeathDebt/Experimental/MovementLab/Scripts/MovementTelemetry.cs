using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeathDebt.Experimental
{
    /// <summary>
    /// Movement R&D lab only. Logs one CSV row per frame plus a per-profile summary of jump presses, takeoffs by kind,
    /// and "missed" presses (a press that produced no takeoff). Files go to env DD_MOVEMENT_LOG_DIR, else
    /// persistentDataPath/MovementTelemetry; never into the repo. Dev diagnostics: string formatting allocates.
    /// </summary>
    public class MovementTelemetry : MonoBehaviour
    {
        public FirstPersonPlayerMotor motor;
        public InputRouter input;
        public MovementLabController lab;
        [Min(0.5f)] public float flushSeconds = 2f;

        class Tally { public int presses, grounded, coyote, buffered, missed, hits; }
        readonly Tally baseline = new Tally(), experimental = new Tally();

        StringBuilder rows;
        string csvPath, summaryPath;
        float flushTimer, pendingPressAge = -1f;
        bool jumpedThisFrame;
        int lastHits;
        Vector3 lastPos;

        public string CsvPath => csvPath;

        public static string OutputDir
        {
            get
            {
                var dir = Environment.GetEnvironmentVariable("DD_MOVEMENT_LOG_DIR");
                return string.IsNullOrEmpty(dir) ? Path.Combine(Application.persistentDataPath, "MovementTelemetry") : dir;
            }
        }

        void OnEnable()
        {
            motor.Jumped += OnJumped;
            Directory.CreateDirectory(OutputDir);
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture); // ms: lab reloads can start within one second
            csvPath = Path.Combine(OutputDir, $"movement_{stamp}.csv");
            summaryPath = Path.Combine(OutputDir, $"movement_{stamp}_summary.txt");
            rows = new StringBuilder("time,frame,profile,station,x,y,z,hSpeed,grounded,jumpPressed,jumpKind,hits\n");
            lastPos = motor.transform.position;
        }

        void OnDisable()
        {
            motor.Jumped -= OnJumped;
            Flush();
            File.WriteAllText(summaryPath, Summary());
        }

        bool Forgiving => motor.feel != null && motor.feel.jumpForgiveness;
        Tally Current => Forgiving ? experimental : baseline;

        string kindThisFrame = "";

        void OnJumped(FirstPersonPlayerMotor.JumpKind kind)
        {
            jumpedThisFrame = true;
            kindThisFrame = kind.ToString();
            var t = Current;
            if (kind == FirstPersonPlayerMotor.JumpKind.Coyote) t.coyote++;
            else if (kind == FirstPersonPlayerMotor.JumpKind.Buffered) t.buffered++;
            else t.grounded++;
            pendingPressAge = -1f;
        }

        // After the motor (default order) has moved this frame.
        void LateUpdate()
        {
            float dt = Time.deltaTime;
            bool pressed = motor.InputEnabled && input.Jump.WasPressedThisFrame();
            var t = Current;
            if (pressed)
            {
                t.presses++;
                if (!jumpedThisFrame) pendingPressAge = 0f;
            }
            else if (pendingPressAge >= 0f)
            {
                pendingPressAge += dt;
                float window = Forgiving ? motor.feel.jumpBufferTime : 0f;
                if (pendingPressAge > window + 1e-4f) { t.missed++; pendingPressAge = -1f; }
            }
            if (lab != null && lab.Hits != lastHits) { t.hits += lab.Hits - lastHits; lastHits = lab.Hits; }

            var p = motor.transform.position;
            float hSpeed = dt > 0f ? new Vector2(p.x - lastPos.x, p.z - lastPos.z).magnitude / dt : 0f;
            lastPos = p;
            rows.AppendFormat(CultureInfo.InvariantCulture, "{0:F3},{1},{2},{3},{4:F3},{5:F3},{6:F3},{7:F2},{8},{9},{10},{11}\n",
                Time.time, Time.frameCount, Forgiving ? "Experimental" : "Baseline", lab != null ? lab.CurrentStation?.name : "",
                p.x, p.y, p.z, hSpeed, motor.IsGrounded ? 1 : 0, pressed ? 1 : 0, kindThisFrame, lab != null ? lab.Hits : 0);
            jumpedThisFrame = false;
            kindThisFrame = "";

            flushTimer += Time.unscaledDeltaTime;
            if (flushTimer >= flushSeconds) Flush();
        }

        void Flush()
        {
            flushTimer = 0f;
            if (rows == null || rows.Length == 0) return;
            File.AppendAllText(csvPath, rows.ToString());
            rows.Clear();
        }

        public string Summary()
        {
            string Line(string name, Tally t) =>
                $"{name}: presses={t.presses} jumps_grounded={t.grounded} jumps_coyote={t.coyote} jumps_buffered={t.buffered} missed_presses={t.missed} hits={t.hits}";
            return Line("Baseline", baseline) + "\n" + Line("Experimental", experimental) + "\n";
        }
    }
}
