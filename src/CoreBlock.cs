using UnityEngine;

namespace StorageCore
{
    /// <summary>Component on the Storage Core piece.</summary>
    public class CoreBlock : MonoBehaviour, Hoverable, Interactable
    {
        private ZNetView _nview;
        private CircleProjector _marker;
        private float _markerUntil;
        private bool _ghost;
        private int _cachedCount = -1;
        private float _cachedAt = -10f;

        private void Awake()
        {
            _nview = GetComponent<ZNetView>();
            _marker = GetComponentInChildren<CircleProjector>(true);
            if (_marker != null)
            {
                _marker.m_radius = ConfigSync.CoreRadius;
                _marker.m_nrOfSegments = Mathf.Clamp(Mathf.RoundToInt(ConfigSync.CoreRadius * 4f), 16, 200);
            }

            _ghost = _nview == null || _nview.GetZDO() == null;
            if (_ghost)
            {
                // Placement preview: always show the range
                if (_marker) _marker.gameObject.SetActive(true);
                return;
            }
            if (_marker) _marker.gameObject.SetActive(false);
            Registry.Cores.Add(this);
        }

        private void OnDestroy()
        {
            Registry.Cores.Remove(this);
            if (StorageUI.CurrentCore == this) StorageUI.Close();
        }

        private void Update()
        {
            if (_marker == null) return;
            // Cores near the spawn point are loaded before the server's radius arrives: follow it when it does.
            float r = ConfigSync.CoreRadius;
            if (_marker.m_radius != r)
            {
                _marker.m_radius = r;
                _marker.m_nrOfSegments = Mathf.Clamp(Mathf.RoundToInt(r * 4f), 16, 200);
            }
            if (_ghost) return;
            bool show = Time.time < _markerUntil;
            if (_marker.gameObject.activeSelf != show) _marker.gameObject.SetActive(show);
        }

        public bool IsValid => _nview != null && _nview.IsValid();

        public string GetHoverText()
        {
            _markerUntil = Time.time + 0.25f;
            if (!PrivateArea.CheckAccess(transform.position, 0f, false, false))
                return Util.Localize(CorePiece.DisplayName + "\n$piece_noaccess");

            if (Time.time - _cachedAt > 1f)
            {
                _cachedAt = Time.time;
                _cachedCount = StorageNetwork.ForCore(this).All.Count;
            }
            return Util.Localize(
                CorePiece.DisplayName +
                "\n[<color=yellow><b>$KEY_Use</b></color>] " + Tr.T("core.hover.open") +
                "\n[<color=yellow><b>Shift + $KEY_Use</b></color>] " + Tr.T("core.hover.deposit") +
                "\n<color=#b0b0b0>" + Tr.F("core.hover.chests", _cachedCount, ConfigSync.CoreRadius.ToString("0")) + "</color>");
        }

        public string GetHoverName() => CorePiece.DisplayName;

        public float GetHoverOffset() => 0f;

        public bool Interact(Humanoid user, bool hold, bool alt)
        {
            if (hold) return false;
            if (user == null || user != Player.m_localPlayer) return false;
            if (!PrivateArea.CheckAccess(transform.position, 0f, true, false)) return true;

            if (alt) QuickDeposit();
            else StorageUI.Open(this);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) => false;

        public void QuickDeposit()
        {
            var net = StorageNetwork.ForCore(this);
            if (net.All.Count == 0)
            {
                Util.Message(Tr.T("core.msg.nochests"), true);
                return;
            }
            Ownership.Use(net.All, () =>
            {
                var player = Player.m_localPlayer;
                if (player == null) return;
                long t = Diagnostics.PerfStart();
                net.DepositAll(player, out int items, out int stacks, out int leftover);
                Diagnostics.PerfEnd(t, "Deposit all (Shift + E)", () => StorageUI.NetSize(net));
                string msg = items > 0 ? Tr.F("deposit.stored", items, stacks) : Tr.T("deposit.nothing");
                if (leftover > 0) msg += " — " + Tr.F("deposit.leftover", leftover);
                Util.Message(msg, true);
                StorageUI.RefreshIfOpen();
            });
        }
    }
}
