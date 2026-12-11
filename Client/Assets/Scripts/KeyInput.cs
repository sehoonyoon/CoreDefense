using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CoreDefense
{
    /// <summary>
    /// 키보드 입력 한 곳에 모으기
    ///
    /// Unity 6.3 부터 예전 입력 방식(Input Manager · Input.GetKey)은 "곧 없어짐" 경고가 뜹니다.
    /// 새 방식(Input System 패키지 · Keyboard.current)을 쓰되,
    /// 패키지가 아직 없는 PC 에서도 빌드가 되도록 둘 다 지원합니다.
    ///
    ///   Project Settings → Player → Active Input Handling
    ///     Input System Package (New)  → 위쪽 #if 가 켜져서 새 방식
    ///     Input Manager (Old)         → 아래쪽 #else 로 예전 방식
    /// </summary>
    public static class KeyInput
    {
        public enum K
        {
            Up, Down, Left, Right, W, A, S, D,
            Space, Q, R, T, P, Escape,
            Alpha1, Alpha2, Keypad1, Keypad2,
        }

        /// <summary>누르고 있는 동안 true</summary>
        public static bool Held(K k)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && kb[ToKey(k)].isPressed;
#else
            return Input.GetKey(ToCode(k));
#endif
        }

        /// <summary>누른 그 프레임에만 true</summary>
        public static bool Pressed(K k)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && kb[ToKey(k)].wasPressedThisFrame;
#else
            return Input.GetKeyDown(ToCode(k));
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private static Key ToKey(K k) => k switch
        {
            K.Up => Key.UpArrow,      K.Down => Key.DownArrow,
            K.Left => Key.LeftArrow,  K.Right => Key.RightArrow,
            K.W => Key.W, K.A => Key.A, K.S => Key.S, K.D => Key.D,
            K.Space => Key.Space, K.Q => Key.Q, K.R => Key.R, K.T => Key.T, K.P => Key.P,
            K.Escape => Key.Escape,
            K.Alpha1 => Key.Digit1,   K.Alpha2 => Key.Digit2,
            K.Keypad1 => Key.Numpad1, K.Keypad2 => Key.Numpad2,
            _ => Key.None,
        };
#else
        private static KeyCode ToCode(K k) => k switch
        {
            K.Up => KeyCode.UpArrow,      K.Down => KeyCode.DownArrow,
            K.Left => KeyCode.LeftArrow,  K.Right => KeyCode.RightArrow,
            K.W => KeyCode.W, K.A => KeyCode.A, K.S => KeyCode.S, K.D => KeyCode.D,
            K.Space => KeyCode.Space, K.Q => KeyCode.Q, K.R => KeyCode.R, K.T => KeyCode.T, K.P => KeyCode.P,
            K.Escape => KeyCode.Escape,
            K.Alpha1 => KeyCode.Alpha1,   K.Alpha2 => KeyCode.Alpha2,
            K.Keypad1 => KeyCode.Keypad1, K.Keypad2 => KeyCode.Keypad2,
            _ => KeyCode.None,
        };
#endif
    }
}
