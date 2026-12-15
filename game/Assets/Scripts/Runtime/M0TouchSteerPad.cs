using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 左半屏“动态水平摇杆”。
///
/// 需求要求转向使用左半屏虚拟摇杆：左半触摸区任意位置按下时，在触点浮现底座，
/// 水平拖动给出连续转向，松开自动回正。只跟踪第一根落在转向区的手指，
/// 避免第二根手指造成转向跳变；右手的油门 / 刹车由各自按钮独立处理（多点触控）。
/// </summary>
public class M0TouchSteerPad : MonoBehaviour,
    IPointerDownHandler,
    IDragHandler,
    IPointerUpHandler
{
    public RectTransform baseVisual;
    public RectTransform knobVisual;

    /// <summary>推到满舵所需的水平行程（像素），由布局按屏幕密度注入。</summary>
    public float radiusPx = 56f;

    private const int InvalidPointerId = -9999;
    private int _pointerId = InvalidPointerId;
    private bool _active;
    private Vector2 _origin;

    public void Configure(RectTransform baseRect, RectTransform knobRect, float radius)
    {
        baseVisual = baseRect;
        knobVisual = knobRect;
        radiusPx = radius;

        if (baseVisual != null) baseVisual.gameObject.SetActive(false);
        SetKnob(0f);
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (_active) return;

        _active = true;
        _pointerId = eventData.pointerId;
        _origin = eventData.position;

        if (baseVisual != null)
        {
            baseVisual.gameObject.SetActive(true);
            // Overlay Canvas 使用像素坐标，RectTransform 原点在左下角，与 pointer position 一致。
            baseVisual.anchoredPosition = _origin;
        }

        M0TouchState.Steer = 0f;
        SetKnob(0f);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (!_active || eventData.pointerId != _pointerId) return;

        float deltaX = eventData.position.x - _origin.x;
        float steer = M0TouchState.HorizontalSteer(deltaX, radiusPx);
        M0TouchState.Steer = steer;
        SetKnob(steer);
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.pointerId == _pointerId) ResetPad();
    }

    private void ResetPad()
    {
        _active = false;
        _pointerId = InvalidPointerId;
        M0TouchState.Steer = 0f;
        SetKnob(0f);

        if (baseVisual != null) baseVisual.gameObject.SetActive(false);
    }

    private void SetKnob(float steer)
    {
        if (knobVisual != null)
        {
            // knob 是底座的子物体，相对底座中心水平偏移。
            knobVisual.anchoredPosition = new Vector2(steer * radiusPx, 0f);
        }
    }

    private void OnDisable()
    {
        _active = false;
        _pointerId = InvalidPointerId;
        M0TouchState.Steer = 0f;
        if (baseVisual != null) baseVisual.gameObject.SetActive(false);
    }
}
