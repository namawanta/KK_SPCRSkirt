using System;
using SPCR;
using UnityEngine;

namespace SPCRSkirt.JobOfflineTests
{
    /// <summary>
    /// af1 only: the in-place setters that compose the Timeline override into a running job must equal a job
    /// initialized with the overridden values. Not part of RunAll (fixed at 7 checks).
    /// </summary>
    public static partial class JobOfflineVerification
    {
        public static CheckResult RunTimelineComposeParity()
        {
            const string Name = "af1-compose-matches-real-job-initialization";
            var gravity = new Vector3(1.5f, -6f, 0.75f);
            const float Tension = 0.92f, Compression = 0.2f;
            bool savedMain = SPCRJointDynamicsJob.ForceMainThread;
            int savedFrame = Time.frameCount;
            var running = new ClockLane();
            var fresh = new ClockLane();
            try
            {
                SPCRJointDynamicsJob.ForceMainThread = true;
                Time.frameCount = 1;
                for (int i = 0; i < fresh.Rig.Points.Length; i++)
                {
                    fresh.Rig.Points[i].Gravity = gravity * fresh.Rig.Points[i].GravityScale;
                    fresh.Rig.Points[i].HorizontalTension = Tension;
                    fresh.Rig.Points[i].HorizontalCompression = Compression;
                }
                if (!running.Initialize() || !fresh.Initialize()) return new CheckResult { Name = Name, Detail = "init failed" };
                bool differed = running.Job.PointGravity(0).x != gravity.x;
                running.Job.SetGravityInPlace(gravity);
                running.Job.SetHorizontalTensionInPlace(Tension);
                running.Job.SetHorizontalCompressionInPlace(Compression);
                for (int i = 0; i < fresh.Rig.Points.Length; i++)
                {
                    Vector3 a = running.Job.PointGravity(i), b = fresh.Job.PointGravity(i);
                    if (a.x != b.x || a.y != b.y || a.z != b.z || running.Job.PointTension(i) != Tension || running.Job.PointCompression(i) != Compression)
                        return new CheckResult { Name = Name, Detail = "job point " + i + " differs from the override" };
                }

                var x = default(SPCRJointDynamicsJob.FrameSnapshot);
                var y = default(SPCRJointDynamicsJob.FrameSnapshot);
                for (int f = 0; f < 180; ++f)
                {
                    Time.frameCount++;
                    running.Tick(1f / 60f);
                    fresh.Tick(1f / 60f);
                    running.Job.CaptureSnapshot(ref x);
                    fresh.Job.CaptureSnapshot(ref y);
                    string diff = CompareSnapshots(f, "compose", ref x, ref y);
                    if (!string.IsNullOrEmpty(diff)) return new CheckResult { Name = Name, Detail = diff };
                }
                return new CheckResult { Name = Name, Passed = differed, Detail = "180 frames bit-equal" };
            }
            catch (Exception ex)
            {
                return new CheckResult { Name = Name, Detail = ex.ToString() };
            }
            finally
            {
                running.Job.Uninitialize();
                fresh.Job.Uninitialize();
                SPCRJointDynamicsJob.ForceMainThread = savedMain;
                Time.frameCount = savedFrame;
            }
        }
    }
}
