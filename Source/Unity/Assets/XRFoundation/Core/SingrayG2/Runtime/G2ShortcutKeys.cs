using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Singray.G2
{
    // Keyboard shortcuts only. Device key events stay on SingrayKeyInput.
    internal static class G2ShortcutKeys
    {
        internal static bool Held(KeyCode key) => Resolve(key)?.isPressed == true;
        internal static bool Pressed(KeyCode key) => Resolve(key)?.wasPressedThisFrame == true;

        private static KeyControl Resolve(KeyCode key)
        {
            var keyboard = Keyboard.current;
            if (keyboard == null) return null;
            switch (key)
            {
                case KeyCode.Return: return keyboard.enterKey;
                case KeyCode.LeftArrow: return keyboard.leftArrowKey;
                case KeyCode.RightArrow: return keyboard.rightArrowKey;
                case KeyCode.UpArrow: return keyboard.upArrowKey;
                case KeyCode.DownArrow: return keyboard.downArrowKey;
                case KeyCode.Alpha0: return keyboard.digit0Key;
                default:
                    int digit = (int)key - (int)KeyCode.Alpha1;
                    if (digit < 0 || digit > 8) return null;
                    return keyboard[(Key)((int)Key.Digit1 + digit)];
            }
        }
    }
}
