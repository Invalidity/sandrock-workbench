using System.Collections.Generic;
using System.Linq;
using Pathea.DynamicWishNs;
using Pathea.FrameworkNs;
using Pathea.ItemNs;
using Pathea.SendGiftNs;
using Pathea.SocialNs;

namespace SandrockWorkbench;

internal sealed class GiftWorth
{
    public ItemEntry Item;
    public GiftResultType Kind;
    public int Favour, Owned;
}

// What a gift would do today, from the same tables and formulas the game uses
// when the gift is handed over (SendGiftController.DoSendGift).
internal static class GiftGuide
{
    public static bool StoryRule(Person p) => Module<SendGiftModule>.Self.HasSpecialGiftRule(p.Id);

    public static List<GiftWorth> For(Person p)
    {
        if (SendGiftData.Get(p.Id) == null) return new List<GiftWorth>();
        var owned = Storages.Owned();
        return ItemCatalog.All.Where(e => !e.Quest && GiftItemData.IsGift(e.Id) && !GiftItemData.IsSpecialGift(e.Id))
            .Select(e => { owned.TryGetValue(e.Id, out int n); return Worth(p.Id, e, e.Grades[0], n); })
            .Where(g => g.Favour > 0).OrderByDescending(g => g.Favour).ThenBy(g => g.Item.Name).ToList();
    }

    public static GiftWorth Worth(int npc, ItemEntry e, GradeType grade, int owned)
    {
        int id = e.Id, gain;
        GiftResultType kind;
        var wish = Module<DynamicWishModule>.Self.GetWishItemData(npc, id);
        if (wish != null)
        {
            kind = GiftResultType.Wish;
            gain = wish.addFavor;
        }
        else
        {
            var usual = SendGiftUtils.GetSendGiftStandardResult(npc, id).resultType;
            kind = SendGiftController.RepeatGiftResultType(npc, usual, Module<SendGiftModule>.Self.GetRepeatGiftCount(npc, id));
            gain = SendGiftUtils.IsGeneralResult(kind) ? SendGiftUtils.GetGiftGainValue(SendGiftData.Get(npc).GetFavorValue(kind), GiftItemData.Get(id)) : 0;
        }
        int favour = kind == GiftResultType.Refuse ? 0 : SendGiftController.GetFavorFixed(npc, SendGiftUtils.GetGiftFavor(id, grade, gain, kind));
        return new GiftWorth { Item = e, Kind = kind, Owned = owned, Favour = Module<SocialModule>.Self.GetFinalFavor(favour) };
    }

    public static string KindName(GiftResultType kind) => kind switch
    {
        GiftResultType.Excellent => "loves",
        GiftResultType.Like => "likes",
        GiftResultType.Wish => "wished for",
        _ => "neutral"
    };
}
