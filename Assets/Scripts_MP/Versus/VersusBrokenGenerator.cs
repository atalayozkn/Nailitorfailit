using TMPro;
using UnityEngine;

// What a broken generator looks like: a blinking red sign above it and sparks, until it is repaired.
public class VersusBrokenGenerator : MonoBehaviour
{
    private const float SparkInterval = 1.2f;
    private const float Height = 1.7f;

    private TextMeshPro sign;
    private float nextSparkAt;

    public static void Show(Generator_Prototype generator, bool broken)
    {
        var effect = generator.GetComponent<VersusBrokenGenerator>();

        if (!broken)
        {
            if (effect != null) Destroy(effect);
            return;
        }

        if (effect == null) generator.gameObject.AddComponent<VersusBrokenGenerator>();
    }

    private void Awake()
    {
        var go = new GameObject("BrokenSign");
        sign = go.AddComponent<TextMeshPro>();
        sign.text = "GENERATOR BROKEN";
        sign.fontSize = 3.2f;
        sign.fontStyle = FontStyles.Bold;
        sign.alignment = TextAlignmentOptions.Center;
        sign.textWrappingMode = TextWrappingModes.NoWrap;
        sign.color = new Color(1f, 0.25f, 0.2f);
        sign.rectTransform.sizeDelta = new Vector2(6f, 1f);
        go.transform.position = transform.position + Vector3.up * Height;
    }

    private void LateUpdate()
    {
        Camera view = Camera.main;
        if (view != null) sign.transform.rotation = view.transform.rotation;

        sign.alpha = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 4f));

        if (Time.time < nextSparkAt) return;
        nextSparkAt = Time.time + SparkInterval;
        VfxManager.Play(VfxId.SocketSpark, transform.position + Vector3.up * 0.6f);
    }

    private void OnDestroy()
    {
        if (sign != null) Destroy(sign.gameObject);
    }
}
