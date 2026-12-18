using System.Collections.Generic;
using UnityEngine;

public class StressReceiver : MonoBehaviour 
{
    /* Receivers register themselves so TraumaInducer can find them without scanning the scene */
    private static readonly List<StressReceiver> _registeredReceivers = new List<StressReceiver>();

    private float _trauma;
    private Vector3 _lastPosition;
    private Vector3 _lastRotation;
    [Tooltip("Exponent for calculating the shake factor. Useful for creating different effect fade outs")]
    public float TraumaExponent = 1;
    [Tooltip("Maximum angle that the gameobject can shake. In euler angles.")]
    public Vector3 MaximumAngularShake = Vector3.one * 5;
    [Tooltip("Maximum translation that the gameobject can receive when applying the shake effect.")]
    public Vector3 MaximumTranslationShake = Vector3.one * .75f;

    private void Awake()
    {
        Register();
    }

    private void OnEnable()
    {
        Register();
    }

    private void OnDestroy()
    {
        _registeredReceivers.Remove(this);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ClearRegistry()
    {
        _registeredReceivers.Clear();
    }

    private void Register()
    {
        if (!_registeredReceivers.Contains(this))
        {
            _registeredReceivers.Add(this);
        }
    }

    /// <summary>
    /// Fills <paramref name="results"/> with the currently active receivers without scanning the scene.
    /// In play mode receivers are kept in a registry; outside play mode (for example when Start is
    /// invoked directly from an editor test) lifecycle callbacks are not guaranteed to run, so the
    /// receiver components themselves are queried instead.
    /// </summary>
    internal static void GetActiveReceivers(List<StressReceiver> results)
    {
        results.Clear();
        if (!Application.isPlaying)
        {
            var found = Object.FindObjectsOfType<StressReceiver>();
            for (var i = 0; i < found.Length; ++i)
            {
                if (found[i].gameObject.activeInHierarchy)
                {
                    results.Add(found[i]);
                }
            }
            return;
        }

        for (var i = _registeredReceivers.Count - 1; i >= 0; --i)
        {
            var receiver = _registeredReceivers[i];
            if (receiver == null)
            {
                _registeredReceivers.RemoveAt(i);
                continue;
            }
            if (receiver.gameObject.activeInHierarchy)
            {
                results.Add(receiver);
            }
        }
    }

    private void Update()
    {
        float shake = Mathf.Pow(_trauma, TraumaExponent);
        /* Only apply this when there is active trauma */
        if(shake > 0)
        {
            var previousRotation = _lastRotation;
            var previousPosition = _lastPosition;
            /* In order to avoid affecting the transform current position and rotation each frame we substract the previous translation and rotation */
            _lastPosition = new Vector3(
                MaximumTranslationShake.x * (Mathf.PerlinNoise(0, Time.time * 25) * 2 - 1),
                MaximumTranslationShake.y * (Mathf.PerlinNoise(1, Time.time * 25) * 2 - 1),
                MaximumTranslationShake.z * (Mathf.PerlinNoise(2, Time.time * 25) * 2 - 1)
            ) * shake;

            _lastRotation = new Vector3(
                MaximumAngularShake.x * (Mathf.PerlinNoise(3, Time.time * 25) * 2 - 1),
                MaximumAngularShake.y * (Mathf.PerlinNoise(4, Time.time * 25) * 2 - 1),
                MaximumAngularShake.z * (Mathf.PerlinNoise(5, Time.time * 25) * 2 - 1)
            ) * shake;

            transform.localPosition += _lastPosition - previousPosition;
            transform.localRotation = Quaternion.Euler(transform.localRotation.eulerAngles + _lastRotation - previousRotation);
            _trauma = Mathf.Clamp01(_trauma - Time.deltaTime);
        }
        else
        {
            if (_lastPosition == Vector3.zero && _lastRotation == Vector3.zero) return;
            /* Clear the transform of any left over translation and rotations */
            transform.localPosition -= _lastPosition;
            transform.localRotation = Quaternion.Euler(transform.localRotation.eulerAngles - _lastRotation);
            _lastPosition = Vector3.zero;
            _lastRotation = Vector3.zero;
        }
    }

    /// <summary>
    ///  Applies a stress value to the current object.
    /// </summary>
    /// <param name="Stress">[0,1] Amount of stress to apply to the object</param>
    public void InduceStress(float Stress)
    {
        _trauma = Mathf.Clamp01(_trauma + Stress);
    }
}