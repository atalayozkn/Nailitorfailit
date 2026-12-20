using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UISliderHelper : MonoBehaviour
{
    [SerializeField] private Slider sliderComponent;
    [Tooltip("Optional: shows how full the bar is, in percent.")]
    [SerializeField] private TMP_Text percentText;

    private void OnEnable() => Localization.Changed += UpdatePercent;
    private void OnDisable() => Localization.Changed -= UpdatePercent;

    public void SetMaxValue(float amount)
    {
        sliderComponent.maxValue = amount;
        UpdatePercent();
    }
    public void UpdateSlider(float amount)
    {
        sliderComponent.value = amount;
        UpdatePercent();
    }

    // Rounded up, so a bar with a little left never says 0. Turkish writes the sign first: %45.
    private void UpdatePercent()
    {
        if (percentText == null) return;
        int percent = Mathf.CeilToInt(sliderComponent.normalizedValue * 100f - 0.01f);
        percentText.text = Localization.IsTurkish ? $"%{percent}" : $"{percent}%";
    }
}
