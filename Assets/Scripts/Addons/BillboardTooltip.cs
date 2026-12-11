using UnityEngine;

namespace SmartParking.Addons
{
    /// <summary>
    /// Keeps a World-Space Canvas oriented toward the Main Camera every frame.
    /// </summary>
    public class BillboardTooltip : MonoBehaviour
    {
        private Camera _mainCamera;

        private void LateUpdate()
        {
            if (_mainCamera == null)
            {
                _mainCamera = Camera.main;
            }

            if (_mainCamera != null)
            {
                transform.forward = _mainCamera.transform.forward;
            }
        }
    }
}
