using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 按住型触屏按钮（右下油门 / 刹车）。
///
/// 只负责“按下写入、松开 / 滑出 / 被系统打断时归零”，具体写入哪个量由
/// <see cref="kind"/> 决定。UGUI 会为每根手指维护独立的指针事件，
/// 因此油门与刹车可以同时按住（多点触控），互不影响。
/// </summary>
public class M0TouchHoldButton : MonoBehaviour,
    IPointerDownHandler,
    IPointerUpHandler,
    IPointerExitHandler
{
    public M0TouchHoldKind kind = M0TouchHoldKind.Throttle;
    public float holdValue = 1f;

    private UnityEngine.UI.Image _image;
    private Color _normalColor;
    private Color _pressedColor;
    private bool _held;

    public void Configure(M0TouchHoldKind buttonKind, Color normalColor)
    {
        kind = buttonKind;
        _normalColor = normalColor;
        _pressedColor = new Color(
            normalColor.r * 0.72f,
            normalColor.g * 0.72f,
            normalColor.b * 0.72f,
            Mathf.Min(1f, normalColor.a + 0.18f));

        _image = GetComponent<UnityEngine.UI.Image>();
        if (_image != null) _image.color = _normalColor;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        // 触摸与鼠标左键在 UGUI 里都报 Left；右键不应当触发油门。
        if (eventData.button != PointerEventData.InputButton.Left) return;

        _held = true;
        Write(holdValue);
        if (_image != null) _image.color = _pressedColor;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        Release();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        // 按住后手指滑出按钮范围即取消，符合常见触屏驾驶键的“滑出松开”预期。
        if (_held) Release();
    }

    private void Release()
    {
        if (!_held) return;
        _held = false;
        Write(0f);
        if (_image != null) _image.color = _normalColor;
    }

    private void Write(float value)
    {
        if (kind == M0TouchHoldKind.Throttle)
        {
            M0TouchState.Throttle = value;
        }
        else
        {
            M0TouchState.Brake = value;
        }
    }

    private void OnDisable()
    {
        // 控件被隐藏 / 场景卸载时强制释放，避免静态状态残留。
        _held = false;
        Write(0f);
    }
}
