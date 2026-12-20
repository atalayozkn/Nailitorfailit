using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace PlayerScripts
{
    public class PlayerStaminaHandler : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Slider staminaSlider;
        [SerializeField] private TextMeshProUGUI staminaText;

        [Header("Energy Settings")]
        [SerializeField] private float maxEnergy = 100f;
        [SerializeField] private float rechargeDelay = 1f;
        [SerializeField] private float perChargeAmount = 1f;
        [SerializeField] private float chargeInterval = 0.1f;

        [Header("Mode Settings")]
        [SerializeField] private float energisedDuration = 10f;
        [SerializeField] private float drainedDuration = 5f;
        [SerializeField] private float drainedMultiplier = 5f;

        [Header("Events")]
        [SerializeField] private UnityEvent onChargeStartEvent;
        [SerializeField] private UnityEvent onChargeStopEvent;

        [SerializeField] private UnityEvent onEnergisedEvent;
        [SerializeField] private UnityEvent onEnergiseReversedEvent;
        [SerializeField] private UnityEvent onDrainedEvent;
        [SerializeField] private UnityEvent onDrainReversedEvent;

        private float currentEnergy;
        private Coroutine chargeRoutine;
        private bool isEnergised;
        private float costMultiplier;
        private float energisedEndTime;
        private float lastConsumeTime = float.NegativeInfinity;

        // Read by StaminaBarVisual, which shows the mode on the bar instead of an effect on the player.
        public float Energy01 => maxEnergy > 0f ? currentEnergy / maxEnergy : 0f;
        public float MaxEnergy => maxEnergy;
        public bool IsEnergised => isEnergised;
        public float EnergisedRemaining01 => isEnergised && energisedDuration > 0f ? Mathf.Clamp01((energisedEndTime - Time.time) / energisedDuration) : 0f;
        // The empty penalty window: stamina hit zero and refills at drainedMultiplier speed.
        public bool IsExhausted => costMultiplier > 1f;
        public bool IsCharging => chargeRoutine != null;
        public bool IsDraining => Time.time - lastConsumeTime < 0.35f;

        private void OnEnable()
        {
            currentEnergy = maxEnergy;
            costMultiplier = 1.0f;
            staminaSlider.maxValue = maxEnergy;
            UpdateUI();
        }

        private void OnDisable()
        {
            CancelInvoke(nameof(StartCharge));
            StopAllCoroutines();
        }

        public void ConsumeEnergy(float value)
        {
            if (isEnergised) return;

            // Multiplayer: stamina is spent twice as fast.
            if (NetworkModeHelper.IsNetworked) value *= 2f;

            if (chargeRoutine != null)
            {
                StopCoroutine(chargeRoutine);
                chargeRoutine = null;
            }

            // Walking calls this with 0 every physics step; only a real cost counts as draining.
            if (value > 0f) lastConsumeTime = Time.time;
            currentEnergy -= value;

            if (currentEnergy <= 0f)
            {
                currentEnergy = 0f;
                BecomeDrained();
            }

            UpdateUI();

            CancelInvoke(nameof(StartCharge));
            Invoke(nameof(StartCharge),rechargeDelay);
        }

        public void GainEnergy(float value)
        {
            currentEnergy += value;

            if (currentEnergy > maxEnergy)
            {
                currentEnergy = maxEnergy;
            }

            UpdateUI();
            BecomeEnergised();
        }

        private void StartCharge()
        {
            if (chargeRoutine != null)
            {
                StopCoroutine(chargeRoutine);
            }

            chargeRoutine = StartCoroutine(ChargeRoutine());
            onChargeStartEvent?.Invoke();
        }

        private IEnumerator ChargeRoutine()
        {
            while (true)
            {
                currentEnergy += perChargeAmount * costMultiplier;

                UpdateUI();

                if (currentEnergy >= maxEnergy)
                {
                    currentEnergy = maxEnergy;
                    UpdateUI();
                    onChargeStopEvent?.Invoke();
                    chargeRoutine = null;
                    yield break;
                }

                yield return new WaitForSeconds(chargeInterval);
            }
        }

        private void BecomeEnergised()
        {
            isEnergised = true;
            energisedEndTime = Time.time + energisedDuration;
            onEnergisedEvent?.Invoke();
            CancelInvoke(nameof(ReverseEnergised));
            Invoke(nameof(ReverseEnergised),energisedDuration);
        }

        private void BecomeDrained()
        {
            // Multiplayer: every copy of the player runs this, only the owner is told.
            bool isOwnPlayer = !NetworkModeHelper.IsNetworked || GetComponentInParent<PlayerNetwork_MP>() is { isOwned: true };
            if (isOwnPlayer) WarningManager.ShowLocal("You're out of stamina!");

            costMultiplier = drainedMultiplier;
            onDrainedEvent?.Invoke();
            CancelInvoke(nameof(ReverseDrained));
            Invoke(nameof(ReverseDrained),drainedDuration);
        }

        private void UpdateUI()
        {
            staminaSlider.value = currentEnergy;
            // staminaText.text = Mathf.FloorToInt(currentEnergy).ToString();
        }

        #region UTILITIES

        private void ReverseEnergised()
        {
            isEnergised = false;
            onEnergiseReversedEvent?.Invoke();
        }

        private void ReverseDrained()
        {
            costMultiplier = 1.0f;
            onDrainReversedEvent?.Invoke();
        }

        public bool HasEnoughEnergy(float value)
        {
            // An energy drink makes movement free, so it must also work with an empty bar (it used to freeze the player,
            // and block climbing curbs, until the bar refilled by itself).
            if (isEnergised) return true;

            float difference = currentEnergy - value;
            return difference > 0f;
        }

        #endregion
    }
}