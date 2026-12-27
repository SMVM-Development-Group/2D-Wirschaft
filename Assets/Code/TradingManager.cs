using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;

/// <summary>
/// MasterClient-authoritative Marketplace & Trading system:
/// - Maintains a SYNCHRONOUS localOffersCache on MasterClient (eliminates double-buy, double-cancel,
///   and rapid-create overwrite exploits caused by async Room.CustomProperties echo delay!)
/// - Resyncs cache cleanly on OnMasterClientSwitched & validates Photon senderActor + resource whitelist
/// - Localized German resource names in all notifications & clean OnDestroy singleton reset
/// </summary>
public class TradingManager : MonoBehaviourPunCallbacks, IOnEventCallback
{
    public static TradingManager Instance;

    private const string OffersPropertyKey = "TradeOffers";
    private const byte ActionCreate = 1;
    private const byte ActionCancel = 2;
    private const byte ActionBuy    = 3;

    private static readonly HashSet<string> AllowedTradeResources = new HashSet<string>
    {
        "holz", "stein", "eisen", "weizen", "fleisch", "wüstenfrucht"
    };

    public delegate void OnOffersUpdatedDelegate();
    public event OnOffersUpdatedDelegate OnOffersUpdated;

    private readonly List<TradingOffer> masterOffersCache = new List<TradingOffer>();
    private bool masterCacheInitialized;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public override void OnEnable()
    {
        base.OnEnable();
        SyncMasterCacheFromRoom();
    }

    private void SyncMasterCacheFromRoom()
    {
        masterOffersCache.Clear();
        masterOffersCache.AddRange(ReadOffersFromRoomProperties());
        masterCacheInitialized = true;
    }

    private List<TradingOffer> ReadOffersFromRoomProperties()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null)
            return new List<TradingOffer>(masterOffersCache);

        if (PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(OffersPropertyKey, out object offersJsonObj))
        {
            string json = offersJsonObj as string;
            if (!string.IsNullOrEmpty(json))
            {
                TradingOfferList list = JsonUtility.FromJson<TradingOfferList>(json);
                if (list != null && list.offers != null)
                    return new List<TradingOffer>(list.offers);
            }
        }
        return new List<TradingOffer>();
    }

    public List<TradingOffer> GetActiveOffers()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null || PhotonNetwork.IsMasterClient)
        {
            if (!masterCacheInitialized) SyncMasterCacheFromRoom();
            return new List<TradingOffer>(masterOffersCache);
        }
        return ReadOffersFromRoomProperties();
    }

    private void PublishOffersAuthoritative()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null)
        {
            OnOffersUpdated?.Invoke();
            return;
        }

        TradingOfferList wrapper = new TradingOfferList { offers = masterOffersCache.ToArray() };
        string json = JsonUtility.ToJson(wrapper);
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { OffersPropertyKey, json } });
        OnOffersUpdated?.Invoke();
    }

    public bool CreateOffer(string resourceType, int amount, int totalPrice)
    {
        if (ResourceManager.Instance == null) return false;
        if (string.IsNullOrEmpty(resourceType) || !AllowedTradeResources.Contains(resourceType) || amount <= 0 || totalPrice < 0)
        {
            NotificationManager.Instance?.Notify("trade_invalid", "Ungültige Ware, Menge oder Preis.", 3f, NotificationType.Warning);
            return false;
        }

        if (!ResourceManager.Instance.HasResource(resourceType, amount))
        {
            NotificationManager.Instance?.Notify("trade_no_res", "Nicht genug Rohstoffe für dieses Angebot.", 3f, NotificationType.Warning);
            return false;
        }

        ResourceManager.Instance.SpendResource(resourceType, amount);

        int actor = NetEvents.LocalActorNumber;
        string sellerName = string.IsNullOrEmpty(PhotonNetwork.NickName) ? $"Kapitän {actor}" : PhotonNetwork.NickName;
        string offerId = System.Guid.NewGuid().ToString("N");

        object[] payload = { ActionCreate, offerId, actor, sellerName, resourceType, amount, totalPrice };

        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient)
            ProcessTradeRequestOnMaster(actor, payload);
        else
            NetEvents.RaiseReliable(NetEvents.TradeActionRequest, payload, ReceiverGroup.MasterClient);

        NotificationManager.Instance?.Notify("trade_created",
            $"Angebot erstellt: {amount} {UITheme.GetResourceDisplayName(resourceType)} für {totalPrice} Gold.", 3f, NotificationType.Info);
        return true;
    }

    public void CancelOffer(string offerId)
    {
        if (string.IsNullOrEmpty(offerId)) return;
        int actor = NetEvents.LocalActorNumber;
        object[] payload = { ActionCancel, offerId, actor };

        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient)
            ProcessTradeRequestOnMaster(actor, payload);
        else
            NetEvents.RaiseReliable(NetEvents.TradeActionRequest, payload, ReceiverGroup.MasterClient);
    }

    public void BuyOffer(string offerId)
    {
        if (ResourceManager.Instance == null || string.IsNullOrEmpty(offerId)) return;

        List<TradingOffer> current = GetActiveOffers();
        TradingOffer preview = current.Find(o => o.offerId == offerId);
        if (preview == null)
        {
            NotificationManager.Instance?.Notify("trade_gone", "Dieses Angebot ist nicht mehr verfügbar.", 3f, NotificationType.Warning);
            return;
        }

        int actor = NetEvents.LocalActorNumber;
        if (preview.sellerActorNumber == actor)
        {
            NotificationManager.Instance?.Notify("trade_self", "Du kannst dein eigenes Angebot nicht kaufen.", 3f, NotificationType.Warning);
            return;
        }

        if (!ResourceManager.Instance.HasResource("gold", preview.totalPrice))
        {
            NotificationManager.Instance?.Notify("trade_no_gold", $"Nicht genug Gold ({preview.totalPrice} benötigt).", 3f, NotificationType.Warning);
            return;
        }

        ResourceManager.Instance.SpendResource("gold", preview.totalPrice);
        object[] payload = { ActionBuy, offerId, actor, preview.totalPrice };

        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient)
            ProcessTradeRequestOnMaster(actor, payload);
        else
            NetEvents.RaiseReliable(NetEvents.TradeActionRequest, payload, ReceiverGroup.MasterClient);
    }

    private void ProcessTradeRequestOnMaster(int authenticatedSender, object[] payload)
    {
        if (payload == null || payload.Length < 2) return;
        if (!masterCacheInitialized) SyncMasterCacheFromRoom();

        byte action = System.Convert.ToByte(payload[0]);
        int sender = authenticatedSender > 0 ? authenticatedSender : NetEvents.LocalActorNumber;

        if (action == ActionCreate && payload.Length >= 7)
        {
            string resType = payload[4] as string;
            int amt = System.Convert.ToInt32(payload[5]);
            int price = System.Convert.ToInt32(payload[6]);
            if (string.IsNullOrEmpty(resType) || !AllowedTradeResources.Contains(resType) || amt <= 0 || price < 0) return;

            TradingOffer offer = new TradingOffer
            {
                offerId = (string)payload[1],
                sellerActorNumber = sender,
                sellerName = (string)payload[3],
                resourceType = resType,
                amount = amt,
                totalPrice = price,
                timestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            masterOffersCache.Add(offer);
            PublishOffersAuthoritative();
            return;
        }

        if (action == ActionCancel && payload.Length >= 3)
        {
            string offerId = (string)payload[1];
            TradingOffer target = masterOffersCache.Find(o => o.offerId == offerId);
            if (target != null && target.sellerActorNumber == sender)
            {
                masterOffersCache.Remove(target);
                PublishOffersAuthoritative();

                object[] res = { ActionCancel, true, target.resourceType, target.amount, 0 };
                SendResultToActor(sender, res);
            }
            return;
        }

        if (action == ActionBuy && payload.Length >= 4)
        {
            string offerId = (string)payload[1];
            int escrowedGold = Mathf.Max(0, System.Convert.ToInt32(payload[3]));

            TradingOffer target = masterOffersCache.Find(o => o.offerId == offerId);
            if (target == null || target.sellerActorNumber == sender || escrowedGold < target.totalPrice)
            {
                object[] failRes = { ActionBuy, false, "", 0, escrowedGold };
                SendResultToActor(sender, failRes);
                return;
            }

            masterOffersCache.Remove(target);
            PublishOffersAuthoritative();

            object[] okRes = { ActionBuy, true, target.resourceType, target.amount, escrowedGold - target.totalPrice };
            SendResultToActor(sender, okRes);

            object[] payData = { target.totalPrice, target.resourceType, target.amount };
            if (!PhotonNetwork.InRoom || target.sellerActorNumber == NetEvents.LocalActorNumber)
                ApplyGoldReceived(target.totalPrice, target.resourceType, target.amount);
            else
                NetEvents.RaiseReliableToActor(NetEvents.GoldTransfer, payData, target.sellerActorNumber);
        }
    }

    private void SendResultToActor(int actor, object[] res)
    {
        if (!PhotonNetwork.InRoom || actor == NetEvents.LocalActorNumber)
            ApplyTradeActionResult(res);
        else
            NetEvents.RaiseReliableToActor(NetEvents.TradeActionResult, res, actor);
    }

    private void ApplyTradeActionResult(object[] data)
    {
        if (data == null || data.Length < 5 || ResourceManager.Instance == null) return;
        byte action = System.Convert.ToByte(data[0]);
        bool success = System.Convert.ToBoolean(data[1]);
        string resourceType = (string)data[2];
        int amount = System.Convert.ToInt32(data[3]);
        int goldRefund = System.Convert.ToInt32(data[4]);
        string niceRes = UITheme.GetResourceDisplayName(resourceType);

        if (action == ActionCancel && success)
        {
            ResourceManager.Instance.AddResource(resourceType, amount);
            NotificationManager.Instance?.Notify("trade_cancel", $"Angebot storniert: +{amount} {niceRes} zurückerhalten.", 3f, NotificationType.Info);
        }
        else if (action == ActionBuy)
        {
            if (success)
            {
                ResourceManager.Instance.AddResource(resourceType, amount);
                if (goldRefund > 0) ResourceManager.Instance.AddResource("gold", goldRefund);
                NotificationManager.Instance?.Notify("trade_bought", $"Kauf erfolgreich: +{amount} {niceRes}!", 3f, NotificationType.Success);
            }
            else
            {
                if (goldRefund > 0) ResourceManager.Instance.AddResource("gold", goldRefund);
                NotificationManager.Instance?.Notify("trade_failed", "Angebot war bereits vergriffen. Gold wurde erstattet.", 3f, NotificationType.Warning);
            }
        }
        OnOffersUpdated?.Invoke();
    }

    private void ApplyGoldReceived(int goldAmount, string resType, int resAmount)
    {
        if (ResourceManager.Instance != null && goldAmount > 0)
            ResourceManager.Instance.AddResource("gold", goldAmount);
        NotificationManager.Instance?.Notify("trade_sold",
            $"Handel abgeschlossen! {resAmount} {UITheme.GetResourceDisplayName(resType)} für +{goldAmount} Gold verkauft.", 4f, NotificationType.Success);
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        if (PhotonNetwork.IsMasterClient)
            SyncMasterCacheFromRoom();
    }

    public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
    {
        if (propertiesThatChanged != null && propertiesThatChanged.ContainsKey(OffersPropertyKey))
        {
            if (!PhotonNetwork.IsMasterClient)
                OnOffersUpdated?.Invoke();
        }
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        if (!PhotonNetwork.IsMasterClient || otherPlayer == null) return;
        if (!masterCacheInitialized) SyncMasterCacheFromRoom();
        int removed = masterOffersCache.RemoveAll(o => o.sellerActorNumber == otherPlayer.ActorNumber);
        if (removed > 0) PublishOffersAuthoritative();
    }

    public void OnEvent(EventData photonEvent)
    {
        if (photonEvent.Code == NetEvents.TradeActionRequest &&
            PhotonNetwork.IsMasterClient &&
            photonEvent.CustomData is object[] reqData)
        {
            ProcessTradeRequestOnMaster(photonEvent.Sender, reqData);
            return;
        }

        if (photonEvent.Code == NetEvents.TradeActionResult &&
            photonEvent.CustomData is object[] resData)
        {
            ApplyTradeActionResult(resData);
            return;
        }

        if (photonEvent.Code == NetEvents.GoldTransfer &&
            photonEvent.CustomData is object[] payData && payData.Length >= 3)
        {
            int gold = System.Convert.ToInt32(payData[0]);
            string resType = (string)payData[1];
            int amt = System.Convert.ToInt32(payData[2]);
            ApplyGoldReceived(gold, resType, amt);
        }
    }
}
