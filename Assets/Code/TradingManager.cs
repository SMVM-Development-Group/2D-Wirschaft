using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;

/// <summary>
/// MasterClient-authoritative Marketplace & Trading system.
/// Fixes:
/// - Eliminates double-buy, buy+cancel, and lost-update race conditions by serializing all
///   mutations (Create, Cancel, Buy) through the MasterClient!
/// - Validates positive amounts, non-negative prices, prevents buying your own offers
/// - Works cleanly in Offline/Solo mode without NullReferenceExceptions
/// - Notifies buyer & seller clearly via NotificationManager
/// </summary>
public class TradingManager : MonoBehaviourPunCallbacks, IOnEventCallback
{
    public static TradingManager Instance;

    private const string OffersPropertyKey = "TradeOffers";
    private const byte ActionCreate = 1;
    private const byte ActionCancel = 2;
    private const byte ActionBuy    = 3;

    public delegate void OnOffersUpdatedDelegate();
    public event OnOffersUpdatedDelegate OnOffersUpdated;

    // MasterClient authoritative offer list (also mirrored to Room CustomProperties)
    private readonly List<TradingOffer> localOffersCache = new List<TradingOffer>();

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }
    }

    public override void OnEnable()
    {
        base.OnEnable();
        PhotonNetwork.AddCallbackTarget(this);
    }

    public override void OnDisable()
    {
        PhotonNetwork.RemoveCallbackTarget(this);
        base.OnDisable();
    }

    public List<TradingOffer> GetActiveOffers()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null)
        {
            return new List<TradingOffer>(localOffersCache);
        }

        if (PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(OffersPropertyKey, out object offersJsonObj))
        {
            string json = offersJsonObj as string;
            if (!string.IsNullOrEmpty(json))
            {
                TradingOfferList list = JsonUtility.FromJson<TradingOfferList>(json);
                if (list != null && list.offers != null)
                {
                    return new List<TradingOffer>(list.offers);
                }
            }
        }
        return new List<TradingOffer>();
    }

    private void PublishOffersAuthoritative(List<TradingOffer> offers)
    {
        localOffersCache.Clear();
        localOffersCache.AddRange(offers);

        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null)
        {
            OnOffersUpdated?.Invoke();
            return;
        }

        TradingOfferList wrapper = new TradingOfferList { offers = offers.ToArray() };
        string json = JsonUtility.ToJson(wrapper);
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable { { OffersPropertyKey, json } });
    }

    public bool CreateOffer(string resourceType, int amount, int totalPrice)
    {
        if (ResourceManager.Instance == null) return false;
        if (string.IsNullOrEmpty(resourceType) || amount <= 0 || totalPrice < 0)
        {
            NotificationManager.Instance?.Notify("trade_invalid", "Ungültige Menge oder ungültiger Preis.", 3f, NotificationType.Warning);
            return false;
        }

        if (!ResourceManager.Instance.HasResource(resourceType, amount))
        {
            NotificationManager.Instance?.Notify("trade_no_res", "Nicht genug Rohstoffe für dieses Angebot.", 3f, NotificationType.Warning);
            return false;
        }

        // Escrow resource immediately
        ResourceManager.Instance.SpendResource(resourceType, amount);

        int actor = NetEvents.LocalActorNumber;
        string sellerName = string.IsNullOrEmpty(PhotonNetwork.NickName) ? $"Spieler {actor}" : PhotonNetwork.NickName;
        string offerId = System.Guid.NewGuid().ToString("N");

        object[] payload = { ActionCreate, offerId, actor, sellerName, resourceType, amount, totalPrice };

        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient)
        {
            ProcessTradeRequestOnMaster(actor, payload);
        }
        else
        {
            NetEvents.RaiseReliable(NetEvents.TradeActionRequest, payload, ReceiverGroup.MasterClient);
        }

        NotificationManager.Instance?.Notify("trade_created", $"Angebot erstellt: {amount} {resourceType} für {totalPrice} Gold.", 3f);
        return true;
    }

    public void CancelOffer(string offerId)
    {
        if (string.IsNullOrEmpty(offerId)) return;
        int actor = NetEvents.LocalActorNumber;
        object[] payload = { ActionCancel, offerId, actor };

        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient)
        {
            ProcessTradeRequestOnMaster(actor, payload);
        }
        else
        {
            NetEvents.RaiseReliable(NetEvents.TradeActionRequest, payload, ReceiverGroup.MasterClient);
        }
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

        // Escrow gold until MasterClient confirms transaction
        ResourceManager.Instance.SpendResource("gold", preview.totalPrice);
        object[] payload = { ActionBuy, offerId, actor, preview.totalPrice };

        if (!PhotonNetwork.InRoom || PhotonNetwork.IsMasterClient)
        {
            ProcessTradeRequestOnMaster(actor, payload);
        }
        else
        {
            NetEvents.RaiseReliable(NetEvents.TradeActionRequest, payload, ReceiverGroup.MasterClient);
        }
    }

    private void ProcessTradeRequestOnMaster(int senderActor, object[] payload)
    {
        if (payload == null || payload.Length < 2) return;
        byte action = System.Convert.ToByte(payload[0]);
        List<TradingOffer> offers = GetActiveOffers();

        if (action == ActionCreate && payload.Length >= 7)
        {
            TradingOffer offer = new TradingOffer
            {
                offerId = (string)payload[1],
                sellerActorNumber = System.Convert.ToInt32(payload[2]),
                sellerName = (string)payload[3],
                resourceType = (string)payload[4],
                amount = System.Convert.ToInt32(payload[5]),
                totalPrice = System.Convert.ToInt32(payload[6]),
                timestamp = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            if (offer.amount > 0 && offer.totalPrice >= 0)
            {
                offers.Add(offer);
                PublishOffersAuthoritative(offers);
            }
            return;
        }

        if (action == ActionCancel && payload.Length >= 3)
        {
            string offerId = (string)payload[1];
            int requester = System.Convert.ToInt32(payload[2]);
            TradingOffer target = offers.Find(o => o.offerId == offerId);
            if (target != null && target.sellerActorNumber == requester)
            {
                offers.Remove(target);
                PublishOffersAuthoritative(offers);

                // Refund escrowed resource back to seller
                object[] res = { ActionCancel, true, target.resourceType, target.amount, 0 };
                SendResultToActor(requester, res);
            }
            return;
        }

        if (action == ActionBuy && payload.Length >= 4)
        {
            string offerId = (string)payload[1];
            int buyerActor = System.Convert.ToInt32(payload[2]);
            int escrowedGold = System.Convert.ToInt32(payload[3]);

            TradingOffer target = offers.Find(o => o.offerId == offerId);
            if (target == null || target.sellerActorNumber == buyerActor || escrowedGold < target.totalPrice)
            {
                // Offer already bought or cancelled -> refund buyer's escrowed gold!
                object[] failRes = { ActionBuy, false, "", 0, escrowedGold };
                SendResultToActor(buyerActor, failRes);
                return;
            }

            offers.Remove(target);
            PublishOffersAuthoritative(offers);

            // Grant resource to buyer
            object[] okRes = { ActionBuy, true, target.resourceType, target.amount, escrowedGold - target.totalPrice };
            SendResultToActor(buyerActor, okRes);

            // Pay seller
            object[] payData = { target.totalPrice, target.resourceType, target.amount };
            if (!PhotonNetwork.InRoom || target.sellerActorNumber == NetEvents.LocalActorNumber)
            {
                ApplyGoldReceived(target.totalPrice, target.resourceType, target.amount);
            }
            else
            {
                NetEvents.RaiseReliableToActor(NetEvents.GoldTransfer, payData, target.sellerActorNumber);
            }
        }
    }

    private void SendResultToActor(int actor, object[] res)
    {
        if (!PhotonNetwork.InRoom || actor == NetEvents.LocalActorNumber)
        {
            ApplyTradeActionResult(res);
        }
        else
        {
            NetEvents.RaiseReliableToActor(NetEvents.TradeActionResult, res, actor);
        }
    }

    private void ApplyTradeActionResult(object[] data)
    {
        if (data == null || data.Length < 5 || ResourceManager.Instance == null) return;
        byte action = System.Convert.ToByte(data[0]);
        bool success = System.Convert.ToBoolean(data[1]);
        string resourceType = (string)data[2];
        int amount = System.Convert.ToInt32(data[3]);
        int goldRefund = System.Convert.ToInt32(data[4]);

        if (action == ActionCancel && success)
        {
            ResourceManager.Instance.AddResource(resourceType, amount);
            NotificationManager.Instance?.Notify("trade_cancel", $"Angebot storniert: +{amount} {resourceType} zurückerhalten.", 3f);
        }
        else if (action == ActionBuy)
        {
            if (success)
            {
                ResourceManager.Instance.AddResource(resourceType, amount);
                if (goldRefund > 0) ResourceManager.Instance.AddResource("gold", goldRefund);
                NotificationManager.Instance?.Notify("trade_bought", $"Kauf erfolgreich: +{amount} {resourceType}!", 3f);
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
        {
            ResourceManager.Instance.AddResource("gold", goldAmount);
        }
        NotificationManager.Instance?.Notify("trade_sold", $"Handel abgeschlossen! {resAmount} {resType} für +{goldAmount} Gold verkauft.", 4f);
    }

    public override void OnRoomPropertiesUpdate(Hashtable propertiesThatChanged)
    {
        if (propertiesThatChanged.ContainsKey(OffersPropertyKey))
        {
            OnOffersUpdated?.Invoke();
        }
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        if (!PhotonNetwork.IsMasterClient || otherPlayer == null) return;
        List<TradingOffer> offers = GetActiveOffers();
        int removed = offers.RemoveAll(o => o.sellerActorNumber == otherPlayer.ActorNumber);
        if (removed > 0)
        {
            PublishOffersAuthoritative(offers);
        }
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
            photonEvent.CustomData is object[] goldData &&
            goldData.Length >= 1)
        {
            int gold = System.Convert.ToInt32(goldData[0]);
            string res = goldData.Length >= 2 ? (string)goldData[1] : "Waren";
            int amt = goldData.Length >= 3 ? System.Convert.ToInt32(goldData[2]) : 0;
            ApplyGoldReceived(gold, res, amt);
        }
    }
}
