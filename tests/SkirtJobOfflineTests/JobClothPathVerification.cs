using System;
using System.Collections.Generic;
using SPCR;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.JobOfflineTests
{
    public static partial class JobOfflineVerification
    {
        // -----------------------------------------------------------------------------------------
        // G-2: the Pick-time cloth hint against the real Job, on one rest pose and one pair of targets.
        //   The hint is an optimistic upper bound (vertical reach at ChainWeight = 1), so it is compared with the Job by
        //   direction only: a reported shortage must overstretch, the proposed chain must not. Lengths are never equated.
        // -----------------------------------------------------------------------------------------
        private const int ClothChains = 8, ClothDepth = 4;
        private const float ClothReach = 1.05f;

        private struct ClothStretch
        {
            /// <summary>Largest excess of a structural edge over its optimistic limit, and largest distance from pin to target.</summary>
            public float Overrun, PinError;
            public bool Valid;
        }

        private static CheckResult RunClothPathStretchContrast()
        {
            int partnerPoint = (ClothDepth - 1) * ClothChains;
            var partnerTarget = new Vector3(0.275f, -0.38f, 0f);
            var target = new Vector3(0f, -0.30f, 0.16f);

            var rig = CreateClothRig();
            var full = EvaluateCloth(rig, 1f, partnerPoint, partnerTarget, target);
            var partial = EvaluateCloth(rig, 0.5f, partnerPoint, partnerTarget, target);
            bool hintOk = full.Kind == SkirtClothHintKind.PartnerShortage && full.PartnerSlot == 0 && full.CandidateChain == 2 &&
                partial.Kind == full.Kind && partial.Available == full.Available && partial.CandidateChain == full.CandidateChain;

            int near = partnerPoint + 1, far = partnerPoint + Math.Max(0, full.CandidateChain);
            var nearFull = RunClothPins(partnerPoint, near, partnerTarget, target, 1f);
            var farFull = RunClothPins(partnerPoint, far, partnerTarget, target, 1f);
            var nearPartial = RunClothPins(partnerPoint, near, partnerTarget, target, 0.5f);
            var farPartial = RunClothPins(partnerPoint, far, partnerTarget, target, 0.5f);

            // Weight 1: the shortage shows up as edge overstretch or as a pin that stays short of its target.
            float threshold = SkirtClothPathLogic.ShortageThreshold;
            bool fullOk = nearFull.Valid && farFull.Valid &&
                nearFull.Overrun + nearFull.PinError >= full.Shortage * 0.5f &&
                farFull.Overrun <= threshold && farFull.PinError <= threshold;
            // Partial weight: the cloth wins, so the same shortage appears as a missed target instead of overstretch,
            // while the proposed chain still reaches both targets.
            bool partialOk = nearPartial.Valid && farPartial.Valid && nearPartial.PinError > threshold &&
                nearPartial.Overrun < nearFull.Overrun && farPartial.Overrun <= threshold && farPartial.PinError <= threshold;

            return new CheckResult
            {
                Name = "g2-cloth-path-hint-vs-real-job-stretch",
                Passed = hintOk && fullOk && partialOk,
                Detail = FormattableString.Invariant(
                    $"hint={full.Kind} available={full.Available:F4} required={full.Required:F4} candidate={full.CandidateChain} ") +
                    $"w1 near={Describe(nearFull)} far={Describe(farFull)} w0.5 near={Describe(nearPartial)} far={Describe(farPartial)}"
            };
        }

        private static string Describe(ClothStretch s)
            => FormattableString.Invariant($"(over={s.Overrun:F4},pin={s.PinError:F4},ok={s.Valid})");

        /// <summary>The shared ring rig without the forces and limits that the hint deliberately ignores.</summary>
        private static SkirtRig CreateClothRig()
        {
            var rig = CreateSkirtRig(0, 0.015f, false, ClothChains, ClothDepth);
            for (int i = 0; i < rig.Points.Length; ++i)
            {
                rig.Points[i].Gravity = Vector3.zero;
                rig.Points[i].Hardness = 0f;
                rig.Points[i].MovableLimitRadius = -1f;
                rig.Points[i].FakeWavePower = 0f;
                rig.Points[i].LimitPower = 0f;
                rig.Points[i].ShearStiffness = rig.Points[i].BendingVertical = rig.Points[i].BendingHorizontal = 0f;
                rig.Points[i].HorizontalTension = rig.Points[i].VerticalStiffness = 1f;
            }
            rig.AngleLimit = new SPCRJointDynamicsJob.AngleLimitConfig { angleLimit = -1f, limitFromRoot = false };
            return rig;
        }

        private static SkirtClothHintResult EvaluateCloth(SkirtRig rig, float weight, int partnerPoint, Vector3 partnerTarget, Vector3 target)
        {
            var graph = new SkirtClothPathGraph();
            graph.Reset(rig.Points.Length);
            foreach (int root in rig.Table.Roots) graph.SetFixed(root);
            foreach (var edge in rig.Table.Edges)
            {
                if (edge.Type == SPCRJointDynamicsController.ConstraintType.Structural_Vertical)
                    graph.AddVertical(edge.IndexA, edge.IndexB, edge.Length, ClothReach);
                else if (edge.Type == SPCRJointDynamicsController.ConstraintType.Structural_Horizontal)
                    graph.AddHorizontal(edge.IndexA, edge.IndexB, edge.Length,
                        rig.Points[edge.IndexA].HorizontalSlack, rig.Points[edge.IndexB].HorizontalSlack);
            }
            var roots = new float[rig.Points.Length];
            foreach (int root in rig.Table.Roots) roots[root] = (rig.InitialPositions[root] - target).magnitude;
            return SkirtClothPathLogic.Evaluate(1, weight, new[] { partnerPoint + 1 },
                new[] { new SkirtClothInstance { Graph = graph, RootRequired = roots } },
                new[]
                {
                    new SkirtClothPartner
                    {
                        Slot = 0, Weight = weight, RequiredDistance = (target - partnerTarget).magnitude, Points = new[] { partnerPoint }
                    }
                },
                1, ClothChains, 63, true, (chain, points) => { points[0] = partnerPoint + chain; return true; });
        }

        /// <summary>Runs the real Job until the pins settle and measures the output pose.</summary>
        private static ClothStretch RunClothPins(int pointA, int pointB, Vector3 targetA, Vector3 targetB, float weight)
        {
            var root = new Transform { position = Vector3.zero, rotation = Quaternion.identity };
            var rig = CreateClothRig();
            var job = new SPCRJointDynamicsJob();
            var result = new ClothStretch();
            try
            {
                if (!InitializeJob(job, root, rig)) return result;
                job.SetGrabGlobalTuning(ClothReach, 2);
                var pins = new SPCRJointDynamicsJob.GrabPinR[SPCRJointDynamicsJob.MaxGrabPins];
                pins[0] = ClothPin(pointA, targetA, weight, 1);
                pins[1] = ClothPin(pointB, targetB, weight, 2);
                for (int frame = 0; frame < 300; ++frame)
                {
                    Time.frameCount++;
                    for (int i = 0; i < rig.PointTransforms.Length; ++i) rig.PointTransforms[i].position = rig.InitialPositions[i];
                    job.SetGrabPins(pins);
                    job.PreSimulation();
                    job.Simulation(root, -1f, -1f, 1f / 60f, 1, Vector3.zero, false, 0f, false, 0f, 0f, 1f, 4, 0f);
                    job.PostSimulation(0f);
                }
                var snap = default(SPCRJointDynamicsJob.FrameSnapshot);
                job.CaptureSnapshot(ref snap);
                result.Valid = true;
                foreach (var edge in rig.Table.Edges)
                {
                    bool vertical = edge.Type == SPCRJointDynamicsController.ConstraintType.Structural_Vertical;
                    if (!vertical && edge.Type != SPCRJointDynamicsController.ConstraintType.Structural_Horizontal) continue;
                    float limit = vertical ? edge.Length * ClothReach
                        : edge.Length + 0.5f * (rig.Points[edge.IndexA].HorizontalSlack + rig.Points[edge.IndexB].HorizontalSlack);
                    float length = (snap.Points[edge.IndexA].Output - snap.Points[edge.IndexB].Output).magnitude;
                    result.Valid &= !float.IsNaN(length) && !float.IsInfinity(length);
                    result.Overrun = Mathf.Max(result.Overrun, length - limit);
                }
                result.PinError = Mathf.Max((snap.Points[pointA].Output - targetA).magnitude, (snap.Points[pointB].Output - targetB).magnitude);
            }
            finally
            {
                job.Uninitialize();
            }
            return result;
        }

        private static SPCRJointDynamicsJob.GrabPinR ClothPin(int point, Vector3 target, float weight, int id)
            => new SPCRJointDynamicsJob.GrabPinR
            {
                Active = 1, PointIndex = point, TargetPosition = target, Weight = weight, ReleaseHardnessScale = 0f, TargetId = id
            };
    }
}
