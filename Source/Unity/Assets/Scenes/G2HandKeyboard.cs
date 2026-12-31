using MixedReality.Toolkit.UX.Experimental;
using TMPro;
using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

namespace Singray.OfficialMrtk3
{
    // Scene adapter only. The MRTK prefab owns editing, caret, keys and preview.
    [DisallowMultipleComponent]
    internal sealed class G2HandKeyboard : MonoBehaviour
    {
        [SerializeField] private NonNativeKeyboard keyboard;
        [SerializeField] private TMP_Text output;
        [SerializeField] private Camera view;
        private string committed = string.Empty;
        private bool editing;

        public void Open()
        {
            if (!isActiveAndEnabled || editing) return;
            if (!view || !output || !keyboard || NonNativeKeyboard.Instance != keyboard)
            {
                Debug.LogError("[G2-Keyboard] Check the sample camera, output and MRTK keyboard.");
                return;
            }

            // Place once per session. Keeping it world-locked avoids chasing a moving key.
            Transform head = view.transform;
            keyboard.transform.SetPositionAndRotation(head.TransformPoint(0f, -0.025f, 0.50f), head.rotation);
            editing = true;
            keyboard.OnTextSubmit.AddListener(Commit);
            keyboard.OnClose.AddListener(Closed);
            keyboard.Open(committed);
            Debug.Log("[G2-Keyboard] Open");
        }

        private void Commit(string value)
        {
            committed = value;
            output.text = string.IsNullOrEmpty(value) ? "Select Keyboard to type" : value;
            Debug.Log("[G2-Keyboard] Submit");
        }

        private void Closed(string _)
        {
            editing = false;
            keyboard.OnTextSubmit.RemoveListener(Commit);
            keyboard.OnClose.RemoveListener(Closed);
            Debug.Log("[G2-Keyboard] Close");
        }

        private void OnDisable()
        {
            if (editing && keyboard) keyboard.Close();
        }
    }
}
