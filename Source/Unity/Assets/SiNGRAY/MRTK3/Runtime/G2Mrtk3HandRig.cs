using System;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;

namespace Singray.Mrtk3
{
    /// <summary>Creates the left and right MRTK3 interactors for a single native G2 scene.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(XRInteractionUpdateOrder.k_InteractionManager - 6)]
    public sealed class G2Mrtk3HandRig : MonoBehaviour
    {
        [SerializeField] private XRInteractionManager interactionManager;
        [SerializeField] private InteractionLayerMask pokeLayers = 1 << 1;
        [SerializeField] private InteractionLayerMask farLayers = 1 << 2;
        [SerializeField] private InteractionLayerMask grabLayers = 1 << 3;
        [SerializeField] private LayerMask farRaycastLayers = 1 << 27;
        [SerializeField, Min(0.01f)] private float nearSwitchDistance = 0.12f;
        [SerializeField, Min(0.01f)] private float grabRadius = 0.035f;
        [SerializeField, Min(0.1f)] private float farRayDistance = 3f;
        [SerializeField] private Collider[] nearPressTargets = Array.Empty<Collider>();
        [SerializeField] private Collider[] nearGrabTargets = Array.Empty<Collider>();
        [SerializeField] private G2RayInteractor rayPrefab;
        [SerializeField] private bool useLeftPalmRayDirection;

        public XRInteractionManager InteractionManager => interactionManager;
        public InteractionLayerMask PokeLayers => pokeLayers;
        public InteractionLayerMask FarLayers => farLayers;
        public InteractionLayerMask GrabLayers => grabLayers;
        public LayerMask FarRaycastLayers => farRaycastLayers;
        public HandInteractors LeftHand { get; private set; }
        public HandInteractors RightHand { get; private set; }

        public sealed class HandInteractors
        {
            public G2HandController Controller { get; }
            public G2PokeInteractor Poke { get; }
            public G2RayInteractor Ray { get; }
            public G2GrabInteractor Grab { get; }

            internal HandInteractors(G2HandController controller, G2PokeInteractor poke,
                G2RayInteractor ray, G2GrabInteractor grab)
            {
                Controller = controller;
                Poke = poke;
                Ray = ray;
                Grab = grab;
            }
        }

        [Header("Optional authored hand controllers")]
        [SerializeField] private G2HandController leftController;
        [SerializeField] private G2HandController rightController;

        public void UseSceneInteractionLayers(InteractionLayerMask layers)
        {
            pokeLayers = farLayers = grabLayers = layers;
        }

        private void Awake()
        {
            if (interactionManager == null)
                interactionManager = GetComponent<XRInteractionManager>();

            if (interactionManager == null)
            {
                Debug.LogError("Assign the scene XR Interaction Manager to the G2 MRTK3 Hand Rig.", this);
                enabled = false;
                return;
            }

            LeftHand = BindOrCreate(leftController, XRNode.LeftHand);
            RightHand = BindOrCreate(rightController, XRNode.RightHand);
        }

        /// <summary>
        /// Replaces the proximity targets for content created at runtime. Assign the same
        /// targets in the Inspector for a static scene.
        /// </summary>
        public void SetNearTargets(Collider[] pressTargets, Collider[] grabTargets)
        {
            nearPressTargets = pressTargets ?? Array.Empty<Collider>();
            nearGrabTargets = grabTargets ?? Array.Empty<Collider>();
            LeftHand?.Poke.SetNearPressTargets(nearPressTargets);
            RightHand?.Poke.SetNearPressTargets(nearPressTargets);
        }

        public void SetRayPrefab(G2RayInteractor prefab) => rayPrefab = prefab;

        public void SetLeftPalmRayDirection(bool enabled) => useLeftPalmRayDirection = enabled;

        private void Update()
        {
            UpdateHand(LeftHand);
            UpdateHand(RightHand);
        }

        private void OnDisable()
        {
            DisableHand(LeftHand);
            DisableHand(RightHand);
        }

        private void UpdateHand(HandInteractors hand)
        {
            bool tracked = hand.Controller.Tracked;
            Vector3 finger = hand.Controller.IndexTip.position;
            Vector3 pinch = hand.Controller.PinchPose.position;
            float distanceSquared = nearSwitchDistance * nearSwitchDistance;
            float grabReach = Mathf.Min(grabRadius + 0.01f, nearSwitchDistance);
            bool nearPress = hand.Poke.hasSelection || (hand.Poke.hasHover && IsNear(finger, nearPressTargets, distanceSquared));
            bool nearGrab = hand.Grab.hasSelection || IsNear(pinch, nearGrabTargets, grabReach * grabReach);

            // Retain an active far selection through release. Yield when a near target is in actual reach.
            hand.Ray.enabled = tracked && (hand.Ray.hasSelection || (!nearPress && !nearGrab));
            hand.Ray.SetLineVisualEnabled(hand.Ray.enabled);
            hand.Poke.enabled = tracked;
            hand.Grab.enabled = tracked;
        }

        private static bool IsNear(Vector3 point, Collider[] targets, float distanceSquared)
        {
            foreach (Collider target in targets)
            {
                if (target != null && target.enabled && target.gameObject.activeInHierarchy &&
                    target.bounds.SqrDistance(point) < distanceSquared)
                    return true;
            }

            return false;
        }

        private static void DisableHand(HandInteractors hand)
        {
            if (hand == null)
                return;

            hand.Poke.enabled = false;
            hand.Ray.enabled = false;
            hand.Ray.SetLineVisualEnabled(false);
            hand.Grab.enabled = false;
        }

        private HandInteractors BindOrCreate(G2HandController hand, XRNode node)
        {
            if (hand == null) return CreateHand(node);
            var poke = hand.GetComponentInChildren<G2PokeInteractor>(true);
            var ray = hand.GetComponentInChildren<G2RayInteractor>(true);
            var grab = hand.GetComponentInChildren<G2GrabInteractor>(true);
            if (hand.Hand != node || !hand.transform.IsChildOf(transform) || !poke || !ray || !grab)
                throw new InvalidOperationException("Invalid G2 MRTK3 controller hierarchy for " + node);
            if (node == XRNode.LeftHand && useLeftPalmRayDirection) hand.UsePalmRayDirection();
            Configure(poke, hand, pokeLayers);
            poke.SetNearPressTargets(nearPressTargets);
            Configure(ray, hand, farLayers);
            ray.raycastMask = farRaycastLayers;
            ray.maxRaycastDistance = farRayDistance;
            ray.UseNativeHand(hand);
            Configure(grab, hand, grabLayers);
            grab.GetComponent<SphereCollider>().radius = grabRadius;
            hand.gameObject.SetActive(true);
            return new HandInteractors(hand, poke, ray, grab);
        }

        private HandInteractors CreateHand(XRNode node)
        {
            Transform root = CreateChild(node.ToString(), transform);
            root.gameObject.SetActive(false);
            var hand = root.gameObject.AddComponent<G2HandController>();
            if (node == XRNode.LeftHand && useLeftPalmRayDirection)
                hand.UsePalmRayDirection();
            hand.Hand = node;
            hand.updateTrackingType = XRBaseController.UpdateType.Update;

            var poke = CreateChild(node + " poke", root).gameObject.AddComponent<G2PokeInteractor>();
            Configure(poke, hand, pokeLayers);
            poke.SetNearPressTargets(nearPressTargets);

            var ray = rayPrefab != null
                ? Instantiate(rayPrefab, root, false)
                : CreateChild(node + " ray", root).gameObject.AddComponent<G2RayInteractor>();
            ray.name = node + " ray";
            Configure(ray, hand, farLayers);
            ray.raycastMask = farRaycastLayers;
            ray.rayOriginTransform = ray.transform;
            ray.maxRaycastDistance = farRayDistance;
            ray.enableUIInteraction = true;
            ray.selectActionTrigger = XRBaseControllerInteractor.InputTriggerType.StateChange;
            ray.UseNativeHand(hand);

            var grabObject = CreateChild(node + " grab", root).gameObject;
            var sphere = grabObject.AddComponent<SphereCollider>();
            sphere.isTrigger = true;
            sphere.radius = grabRadius;
            var body = grabObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var grab = grabObject.AddComponent<G2GrabInteractor>();
            Configure(grab, hand, grabLayers);
            grab.selectActionTrigger = XRBaseControllerInteractor.InputTriggerType.StateChange;

            root.gameObject.SetActive(true);
            return new HandInteractors(hand, poke, ray, grab);
        }

        private void Configure(XRBaseControllerInteractor interactor, G2HandController controller,
            InteractionLayerMask layers)
        {
            interactor.xrController = controller;
            interactor.interactionManager = interactionManager;
            interactor.interactionLayers = layers;
            interactor.enabled = false;
        }

        private static Transform CreateChild(string name, Transform parent)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }
    }
}
