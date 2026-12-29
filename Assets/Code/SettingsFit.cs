using UnityEngine;

public sealed class SettingsFit : MonoBehaviour
{
    void OnEnable() => Fit();
    void OnRectTransformDimensionsChange() => Fit();
    void Fit()
    {
        if (transform.parent is not RectTransform parent) return;
        var box = (RectTransform)transform;
        var area = parent.rect.size;
        if (area.x <= 0 || area.y <= 0) return;
        float scale = Mathf.Min(1, (area.x-20)/790, (area.y-20)/610);
        box.localScale = Vector3.one * Mathf.Max(.1f, scale);
    }
}
