using System;
using System.Collections.Generic;
using UnityEngine;
using ModuleWheels;
using KSP.Localization;

namespace BetterLandingLegs
{
    public class ModuleBetterLandingLeg : PartModule
    {
        private const string GroupName = "BetterLandingLegs";
        private const string GroupDisplay = "#LOC_BLL_Group";

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true,
            guiName = "#LOC_BLL_AnchorMode", groupName = GroupName, groupDisplayName = GroupDisplay, groupStartCollapsed = false),
         UI_Toggle(disabledText = "#LOC_BLL_Off", enabledText = "#LOC_BLL_On")]
        public bool anchorEnabled = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true,
            guiName = "#LOC_BLL_StabLock", groupName = GroupName, groupDisplayName = GroupDisplay),
         UI_Toggle(disabledText = "#LOC_BLL_Off", enabledText = "#LOC_BLL_On")]
        public bool stabilizationLockEnabled = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true,
            guiName = "#LOC_BLL_Friction", groupName = GroupName, groupDisplayName = GroupDisplay),
         UI_FloatRange(minValue = 1.0f, maxValue = 3.5f, stepIncrement = 0.25f)]
        public float anchorFrictionMultiplier = 2.5f;

        [KSPField(isPersistant = false)]
        public float baseFriction = 1.0f;

        [KSPField(isPersistant = false)]
        public float maxAnchorSpeed = 0.35f;

        [KSPField(isPersistant = false)]
        public float stabilizationDuration = 2.5f;

        [KSPField(isPersistant = false, guiActive = true, guiActiveEditor = false,
            guiName = "#LOC_BLL_Status", groupName = GroupName, groupDisplayName = GroupDisplay)]
        public string statusText = "";

        [KSPEvent(guiActive = true, guiName = "#LOC_BLL_Release",
            groupName = GroupName, groupDisplayName = GroupDisplay)]
        public void ForceReleaseAnchor()
        {
            if (vessel != null) ReleaseHardLock(vessel);
            RestoreSpring();
            ApplyAnchor(false);
            releaseCooldown = 3.0f;
            SetStatus("#LOC_BLL_Status_ManualRelease");
        }

        private ModuleWheelBase wheelBase;
        private ModuleWheelSuspension suspension;
        private float originalSpring = 1.0f;
        private float originalDamper = 1.0f;
        private bool springSoftened = false;

        private bool isAnchored = false;
        private bool wasInWarpOrPacked = true;
        private float releaseCooldown = 0f;
        private string lastStatusKey = "";

        private static readonly Dictionary<Guid, FixedJoint> vesselLocks = new Dictionary<Guid, FixedJoint>();
        private static readonly Dictionary<Guid, float> lockEndTimes = new Dictionary<Guid, float>();
        private static bool staticEventsRegistered = false;

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            wheelBase = part.FindModuleImplementing<ModuleWheelBase>();
            suspension = part.FindModuleImplementing<ModuleWheelSuspension>();

            if (suspension != null)
            {
                originalSpring = Mathf.Max(0.1f, suspension.springTweakable);
                originalDamper = Mathf.Max(0.1f, suspension.damperTweakable);
            }

            SetStatus("#LOC_BLL_Status_Waiting");

            if (HighLogic.LoadedSceneIsFlight)
            {
                GameEvents.onVesselGoOffRails.Add(OnVesselOffRails);
                GameEvents.onFlightReady.Add(OnFlightReady);

                if (!staticEventsRegistered)
                {
                    GameEvents.onVesselWillDestroy.Add(OnVesselWillDestroy);
                    GameEvents.onGameSceneSwitchRequested.Add(OnSceneSwitch);
                    staticEventsRegistered = true;
                }
            }
        }

        public void OnDestroy()
        {
            GameEvents.onVesselGoOffRails.Remove(OnVesselOffRails);
            GameEvents.onFlightReady.Remove(OnFlightReady);

            if (vessel != null)
            {
                RestoreSpring();
                ReleaseHardLock(vessel);
            }
        }

        private static void OnVesselWillDestroy(Vessel v)
        {
            if (v != null) ReleaseHardLock(v);
        }

        private static void OnSceneSwitch(GameEvents.FromToAction<GameScenes, GameScenes> data)
        {
            foreach (var kvp in vesselLocks)
            {
                if (kvp.Value != null) Destroy(kvp.Value);
            }
            vesselLocks.Clear();
            lockEndTimes.Clear();
        }

        private void OnFlightReady()
        {
            if (vessel != null && stabilizationLockEnabled && vessel.LandedOrSplashed)
            {
                SoftenSpring();
                EngageHardLock(vessel, stabilizationDuration);
            }
        }

        private void OnVesselOffRails(Vessel v)
        {
            if (v == null || v != vessel || !stabilizationLockEnabled)
                return;

            if (v.LandedOrSplashed || (wheelBase != null && wheelBase.isGrounded))
            {
                SoftenSpring();
                EngageHardLock(v, stabilizationDuration);
            }
        }

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || wheelBase == null || vessel == null)
                return;

            bool inWarpOrPacked = (TimeWarp.CurrentRate > 1.0f) || part.packed || vessel.packed;
            bool throttleActive = vessel.ctrlState != null && vessel.ctrlState.mainThrottle > 0.01f;

            // 1. lockfixinwarp
            if (inWarpOrPacked)
            {
                wasInWarpOrPacked = true;
                ReleaseHardLock(vessel);
                RestoreSpring();
                if (isAnchored) ApplyAnchor(false);
                SetStatus("#LOC_BLL_Status_Warp");
                return;
            }

            // 2. Первый кадр после распаковки
            if (wasInWarpOrPacked)
            {
                wasInWarpOrPacked = false;
                if (stabilizationLockEnabled && !throttleActive && (vessel.LandedOrSplashed || wheelBase.isGrounded))
                {
                    SoftenSpring();
                    EngageHardLock(vessel, stabilizationDuration);
                }
            }

            // 3. throttle will off fix
            if (throttleActive)
            {
                ReleaseHardLock(vessel);
                RestoreSpring();
                if (isAnchored) ApplyAnchor(false);
                SetStatus("#LOC_BLL_Status_Launch");
                return;
            }

            // 4. stabspringfixes
            if (lockEndTimes.TryGetValue(vessel.id, out float endTime))
            {
                float remaining = endTime - Time.fixedTime;
                if (remaining > 0f)
                {
                    SetStatus("#LOC_BLL_Status_Stabilizing");

                    if (suspension != null && springSoftened && remaining < 1.0f)
                    {
                        float t = Mathf.Clamp01(1.0f - remaining);
                        suspension.springTweakable = Mathf.Lerp(0.05f, originalSpring, t);
                    }
                    return;
                }
                else
                {
                    vessel.SetWorldVelocity(Vector3d.zero);
                    RestoreSpring();
                    ReleaseHardLock(vessel);
                }
            }

            if (releaseCooldown > 0f)
            {
                releaseCooldown -= Time.fixedDeltaTime;
                return;
            }

            // 5. anker work
            if (!anchorEnabled)
            {
                if (isAnchored) ApplyAnchor(false);
                SetStatus("#LOC_BLL_Status_Disabled");
                return;
            }

            if (!wheelBase.isGrounded)
            {
                if (isAnchored) ApplyAnchor(false);
                SetStatus("#LOC_BLL_Status_Airborne");
                return;
            }

            if (vessel.srfSpeed < maxAnchorSpeed)
            {
                if (!isAnchored) ApplyAnchor(true);
                SetStatus("#LOC_BLL_Status_GripActive");
            }
            else
            {
                if (isAnchored) ApplyAnchor(false);
                SetStatus("#LOC_BLL_Status_Moving");
            }
        }

        private void SetStatus(string key)
        {
            if (lastStatusKey == key) return;
            lastStatusKey = key;
            statusText = Localizer.Format(key);
        }

        private void SoftenSpring()
        {
            if (suspension == null) return;
            if (!springSoftened)
            {
                originalSpring = Mathf.Max(0.1f, suspension.springTweakable);
                originalDamper = Mathf.Max(0.1f, suspension.damperTweakable);
                springSoftened = true;
            }
            suspension.springTweakable = 0.05f;
            suspension.damperTweakable = Mathf.Min(2.0f, originalDamper * 1.5f);
        }

        private void RestoreSpring()
        {
            if (suspension == null || !springSoftened) return;
            suspension.springTweakable = originalSpring;
            suspension.damperTweakable = originalDamper;
            springSoftened = false;
        }

        private static void EngageHardLock(Vessel v, float duration)
        {
            if (v == null || v.rootPart == null || v.rootPart.Rigidbody == null)
                return;

            v.SetWorldVelocity(Vector3d.zero);
            lockEndTimes[v.id] = Time.fixedTime + duration;

            if (vesselLocks.TryGetValue(v.id, out FixedJoint existing) && existing != null)
                return;

            FixedJoint joint = v.rootPart.gameObject.AddComponent<FixedJoint>();
            joint.breakForce = Mathf.Infinity;
            joint.breakTorque = Mathf.Infinity;
            vesselLocks[v.id] = joint;
        }

        private static void ReleaseHardLock(Vessel v)
        {
            if (v == null) return;

            if (vesselLocks.TryGetValue(v.id, out FixedJoint joint))
            {
                if (joint != null)
                {
                    Destroy(joint);
                }
                vesselLocks.Remove(v.id);
            }

            lockEndTimes.Remove(v.id);
        }

        private void ApplyAnchor(bool enable)
        {
            isAnchored = enable;

            if (wheelBase != null)
            {
                float safeMult = Mathf.Clamp(anchorFrictionMultiplier, 1.0f, 3.5f);
                wheelBase.frictionMultiplier = enable ? baseFriction * safeMult : baseFriction;
            }
        }
    }
}