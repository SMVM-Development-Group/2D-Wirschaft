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
        var size = box.rect.size;
        if (size.x <= 0 || size.y <= 0) return;
        float scale = Mathf.Min(1f, (area.x - 20f) / size.x, (area.y - 20f) / size.y);
        box.localScale = Vector3.one * Mathf.Max(.1f, scale);
    }
}
