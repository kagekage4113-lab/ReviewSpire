using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Runs;
using SpireAdvisor;
using SpireAdvisor.Decisions;
using SpireHost.Driver;

namespace CoachTest
{
    /// <summary>
    /// 戦闘の中の1手を、プレイヤーと同じ入口(札を出す・ボタンを押す)で打つ。リプレイMODの練習の窓で、AIに打たせる時だけ使う(AutoPlay.cs)。ふつうに遊ぶ窓では動かない。
    /// SpireAdvisor 1.9.0 の Assist.cs(MIT、YuuLuo)から、戦闘で使う分だけを写した。打てるかどうかは、ゲームが自分で確かめる。
    /// </summary>
    internal static class Hands
    {
        /// <summary>打てたら true</summary>
        public static async Task<bool> Play(Decision d, int row)
        {
            LegalAction a = d.Actions[row];
            try
            {
                switch (a.Verb)
                {
                    case Verb.PlayCard:
                        return a.Source.Card.TryManualPlay(a.Target.IsNone ? null : a.Target.Creature);
                    case Verb.UsePotion:
                    {
                        Player owner = a.Source.PotionOwner;
                        PotionModel? potion = a.Source.Index >= 0 && a.Source.Index < owner.PotionSlots.Count ? owner.PotionSlots[a.Source.Index] : null;
                        if (potion == null) return false;
                        potion.EnqueueManualUse(a.Target.IsNone ? a.Payload as MegaCrit.Sts2.Core.Entities.Creatures.Creature : a.Target.Creature);
                        return true;
                    }
                    case Verb.DiscardPotion:
                        RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(new DiscardPotionGameAction(a.Source.PotionOwner, (uint)a.Source.Index, CombatManager.Instance.IsInProgress));
                        return true;
                    case Verb.EndTurn:
                    {
                        NEndTurnButton? b = NCombatRoom.Instance?.Ui?.EndTurnButton;
                        if (b == null) return false;
                        b.CallReleaseLogic();
                        return true;
                    }
                }
                return d.Kind == DecisionKind.CardSelect && await CardSelect(a, (CardSelectContext)d.Context!);
            }
            finally { try { NHoverTipSet.Clear(); } catch { } }      // 札を出した後に、説明の吹き出しが残らないように
        }

        public static List<T> FindAll<T>(Node start) where T : Node
        {
            List<T> found = new List<T>();
            Rec(start, found);
            return found;
        }

        private static void Rec<T>(Node n, List<T> found) where T : Node
        {
            if (!GodotObject.IsInstanceValid(n))
            {
                return;
            }
            if (n is T t)
            {
                found.Add(t);
            }
            foreach (Node c in n.GetChildren())
            {
                Rec(c, found);
            }
        }

        internal static bool Clickable(Control? c) => c != null && GodotObject.IsInstanceValid(c) && c.IsVisibleInTree() && !c.IsQueuedForDeletion() && (c is not NClickableControl cc || cc.IsEnabled);

        internal static NConfirmButton? FindDeckConfirmButton(Node screen, bool preferPreview)
        {
            if (!GodotObject.IsInstanceValid(screen))
            {
                return null;
            }
            NConfirmButton? preview = null;
            NConfirmButton? main = null;
            switch (screen)
            {
                case NDeckCardSelectScreen dc:
                    if (dc._previewContainer != null && GodotObject.IsInstanceValid(dc._previewContainer) && dc._previewContainer.Visible)
                    {
                        preview = dc._previewConfirmButton;
                    }
                    main = dc._confirmButton;
                    break;
                case NDeckTransformSelectScreen dt:
                    if (dt._previewContainer != null && GodotObject.IsInstanceValid(dt._previewContainer) && dt._previewContainer.Visible)
                    {
                        preview = dt._previewConfirmButton;
                    }
                    main = dt._confirmButton;
                    break;
                case NDeckUpgradeSelectScreen du:
                    if (du._upgradeSinglePreviewContainer != null && GodotObject.IsInstanceValid(du._upgradeSinglePreviewContainer) && du._upgradeSinglePreviewContainer.Visible)
                    {
                        preview = du._singlePreviewConfirmButton;
                    }
                    else if (du._upgradeMultiPreviewContainer != null && GodotObject.IsInstanceValid(du._upgradeMultiPreviewContainer) && du._upgradeMultiPreviewContainer.Visible)
                    {
                        preview = du._multiPreviewConfirmButton;
                    }
                    break;
                case NDeckEnchantSelectScreen de:
                    if (de._enchantSinglePreviewContainer != null && GodotObject.IsInstanceValid(de._enchantSinglePreviewContainer) && de._enchantSinglePreviewContainer.Visible)
                    {
                        preview = de._singlePreviewConfirmButton;
                    }
                    else if (de._enchantMultiPreviewContainer != null && GodotObject.IsInstanceValid(de._enchantMultiPreviewContainer) && de._enchantMultiPreviewContainer.Visible)
                    {
                        preview = de._multiPreviewConfirmButton;
                    }
                    main = de._confirmButton;
                    break;
                case NSimpleCardSelectScreen sc:
                    main = sc._confirmButton;
                    break;
                case NCombatPileCardSelectScreen cp:
                    main = cp._confirmButton;
                    break;
                default:
                    return FindAll<NConfirmButton>(screen).FirstOrDefault(Clickable);
            }
            if (preferPreview)
            {
                if (Clickable(preview))
                {
                    return preview;
                }
                if (Clickable(main))
                {
                    return main;
                }
            }
            else
            {
                if (Clickable(main))
                {
                    return main;
                }
                if (Clickable(preview))
                {
                    return preview;
                }
            }
            return null;
        }

        internal static void FindDeckCancelButtons(Node screen, out NBackButton? previewCancel, out NBackButton? closeBtn)
        {
            previewCancel = null;
            closeBtn = null;
            if (!GodotObject.IsInstanceValid(screen))
            {
                return;
            }
            switch (screen)
            {
                case NDeckCardSelectScreen dc:
                    if (dc._previewContainer != null && GodotObject.IsInstanceValid(dc._previewContainer) && dc._previewContainer.Visible)
                    {
                        previewCancel = dc._previewCancelButton;
                    }
                    closeBtn = dc._closeButton;
                    break;
                case NDeckTransformSelectScreen dt:
                    if (dt._previewContainer != null && GodotObject.IsInstanceValid(dt._previewContainer) && dt._previewContainer.Visible)
                    {
                        previewCancel = dt._previewCancelButton;
                    }
                    closeBtn = dt._closeButton;
                    break;
                case NDeckUpgradeSelectScreen du:
                    if (du._upgradeSinglePreviewContainer != null && GodotObject.IsInstanceValid(du._upgradeSinglePreviewContainer) && du._upgradeSinglePreviewContainer.Visible)
                    {
                        previewCancel = du._singlePreviewCancelButton;
                    }
                    else if (du._upgradeMultiPreviewContainer != null && GodotObject.IsInstanceValid(du._upgradeMultiPreviewContainer) && du._upgradeMultiPreviewContainer.Visible)
                    {
                        previewCancel = du._multiPreviewCancelButton;
                    }
                    closeBtn = du._closeButton;
                    break;
                case NDeckEnchantSelectScreen de:
                    if (de._enchantSinglePreviewContainer != null && GodotObject.IsInstanceValid(de._enchantSinglePreviewContainer) && de._enchantSinglePreviewContainer.Visible)
                    {
                        previewCancel = de._singlePreviewCancelButton;
                    }
                    else if (de._enchantMultiPreviewContainer != null && GodotObject.IsInstanceValid(de._enchantMultiPreviewContainer) && de._enchantMultiPreviewContainer.Visible)
                    {
                        previewCancel = de._multiPreviewCancelButton;
                    }
                    closeBtn = de._closeButton;
                    break;
            }
        }

        private static async Task<bool> CardSelect(LegalAction a, CardSelectContext sel)
        {
            IOverlayScreen? top = NOverlayStack.Instance?.Peek();
            NPlayerHand? hand = NPlayerHand.Instance;
            bool handMode = sel.Kind is CardSelectKind.Hand or CardSelectKind.HandDiscard or CardSelectKind.HandUpgrade;
            if (handMode && hand?.PeekButton != null && GodotObject.IsInstanceValid(hand.PeekButton) && hand.PeekButton.IsPeeking)
            {
                hand.PeekButton.SetPeeking(false);
                await Assist.Frames(2);
                hand = NPlayerHand.Instance;
            }
            else if (!handMode && top is NCardGridSelectionScreen peekGrid && peekGrid._peekButton != null && GodotObject.IsInstanceValid(peekGrid._peekButton) && peekGrid._peekButton.IsPeeking)
            {
                peekGrid._peekButton.SetPeeking(false);
                await Assist.Frames(2);
                top = NOverlayStack.Instance?.Peek();
            }
            else if (!handMode && top is NChooseACardSelectionScreen peekChoose && peekChoose._peekButton != null && GodotObject.IsInstanceValid(peekChoose._peekButton) && peekChoose._peekButton.IsPeeking)
            {
                peekChoose._peekButton.SetPeeking(false);
                await Assist.Frames(2);
                top = NOverlayStack.Instance?.Peek();
            }
            switch (a.Verb)
            {
                case Verb.SelectCard:
                {
                    CardSelectBuilder? b = Driver.Scan?.Selection;
                    List<CardModel> instances = new List<CardModel>();
                    if (b != null)
                    {
                        foreach (CardModel c in b.Raw)
                        {
                            if (b.OrdinalOf(c) == a.Source.Index && !sel.Picked.Contains(c))
                            {
                                instances.Add(c);
                            }
                        }
                    }
                    else
                    {
                        instances.Add(a.Source.Card);
                    }
                    if (handMode)
                    {
                        NHandCardHolder? h = hand?.ActiveHolders.FirstOrDefault(x => GodotObject.IsInstanceValid(x) && x.CardNode?.Model is CardModel cm && instances.Contains(cm));
                        if (h == null)
                        {
                            return false;
                        }
                        h.EmitSignal(NCardHolder.SignalName.Pressed, h);
                        return true;
                    }
                    if (top is not Node screen)
                    {
                        return false;
                    }
                    NCardHolder? holder = FindAll<NCardHolder>(screen).FirstOrDefault(x => x.CardModel != null && instances.Contains(x.CardModel) && x.IsVisibleInTree());
                    if (screen is NCardGridSelectionScreen grid && grid._grid != null)
                    {
                        NCardGrid cardGrid = grid._grid;
                        CardModel? targetCard = null;
                        if (holder == null)
                        {
                            // NCardGrid virtualizes off-screen rows in a sliding window; scroll target card into view first
                            // so viewers see it and NCardGrid allocates its NGridCardHolder.
                            IReadOnlyList<CardModel> sorted = cardGrid.SortedCards;
                            int cardIdx = -1;
                            for (int i = 0; i < sorted.Count; i++)
                            {
                                if (instances.Contains(sorted[i]))
                                {
                                    cardIdx = i;
                                    targetCard = sorted[i];
                                    break;
                                }
                            }
                            if (cardIdx >= 0 && targetCard != null)
                            {
                                int cols = Math.Max(1, cardGrid.Columns);
                                int row = cardIdx / cols;
                                float stepY = cardGrid._cardSize.Y + cardGrid.CardPadding;
                                float cardY = cardGrid.YOffset + 80f + cardGrid._cardSize.Y * 0.5f + row * stepY;
                                float desired = -cardY + cardGrid.Size.Y * 0.5f;
                                float lo = Math.Min(cardGrid.ScrollLimitBottom, cardGrid.ScrollLimitTop);
                                float hi = Math.Max(cardGrid.ScrollLimitBottom, cardGrid.ScrollLimitTop);
                                float targetY = Math.Clamp(desired, lo, hi);
                                cardGrid.SetScrollPosition(targetY);
                                int maxSteps = Math.Max(8, cardGrid.GetTotalRowCount() + 4);
                                for (int step = 0; step < maxSteps; step++)
                                {
                                    await Assist.Frames(2);
                                    if (!GodotObject.IsInstanceValid(cardGrid))
                                    {
                                        return false;
                                    }
                                    cardGrid.AllocateCardHolders();
                                    holder = cardGrid.GetCardHolder(targetCard);
                                    if (holder != null && holder.IsVisibleInTree())
                                    {
                                        break;
                                    }
                                }
                                if (holder != null)
                                {
                                    await Assist.Frames(6);
                                    if (!GodotObject.IsInstanceValid(cardGrid) || !GodotObject.IsInstanceValid(holder))
                                    {
                                        return false;
                                    }
                                }
                            }
                        }
                        if (holder != null)
                        {
                            cardGrid.EmitSignal(NCardGrid.SignalName.HolderPressed, holder);
                            return true;
                        }
                        targetCard ??= instances.FirstOrDefault();
                        if (targetCard != null && GodotObject.IsInstanceValid(grid))
                        {
                            Log.Info($"assist: CardSelect grid fallback OnCardClicked for '{targetCard.Id.Entry}' (off-window holder)");
                            grid.OnCardClicked(targetCard);
                            return true;
                        }
                        return false;
                    }
                    if (holder == null)
                    {
                        return false;
                    }
                    holder.EmitSignal(NCardHolder.SignalName.Pressed, holder);
                    return true;
                }
                case Verb.ConfirmSelection:
                {
                    if (handMode)
                    {
                        NConfirmButton? cb = hand?._selectModeConfirmButton;
                        if (!Clickable(cb))
                        {
                            return false;
                        }
                        cb!.ForceClick();
                        return true;
                    }
                    if (top is not Node screen || !GodotObject.IsInstanceValid(screen))
                    {
                        return false;
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        if (!GodotObject.IsInstanceValid(screen))
                        {
                            return true;
                        }
                        NConfirmButton? c = FindDeckConfirmButton(screen, preferPreview: true);
                        if (c == null)
                        {
                            return i > 0;
                        }
                        c.ForceClick();
                        await Assist.Frames(4);
                        if (NOverlayStack.Instance?.Peek() != top)
                        {
                            return true;
                        }
                    }
                    return NOverlayStack.Instance?.Peek() != top;
                }
                case Verb.Skip:
                {
                    if (top is NChooseACardSelectionScreen choose)
                    {
                        if (!Clickable(choose._skipButton))
                        {
                            return false;
                        }
                        choose._skipButton.ForceClick();
                        return true;
                    }
                    if (handMode)
                    {
                        NConfirmButton? cb = hand?._selectModeConfirmButton;
                        if (!Clickable(cb))
                        {
                            return false;
                        }
                        cb!.ForceClick();
                        return true;
                    }
                    if (top is Node s2 && GodotObject.IsInstanceValid(s2))
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            if (!GodotObject.IsInstanceValid(s2))
                            {
                                return true;
                            }
                            NConfirmButton? c = FindDeckConfirmButton(s2, preferPreview: true);
                            if (c == null)
                            {
                                return i > 0;
                            }
                            c.ForceClick();
                            await Assist.Frames(4);
                            if (NOverlayStack.Instance?.Peek() != top)
                            {
                                return true;
                            }
                        }
                        return NOverlayStack.Instance?.Peek() != top;
                    }
                    return false;
                }
                case Verb.Cancel:
                {
                    if (top is not Node screen || !GodotObject.IsInstanceValid(screen))
                    {
                        return false;
                    }
                    FindDeckCancelButtons(screen, out NBackButton? previewCancel, out NBackButton? closeBtn);
                    if (Clickable(previewCancel))
                    {
                        previewCancel!.ForceClick();
                        await Assist.Frames(4);
                        if (!GodotObject.IsInstanceValid(screen) || NOverlayStack.Instance?.Peek() != top)
                        {
                            return true;
                        }
                    }
                    NBackButton? back = Clickable(closeBtn)
                        ? closeBtn
                        : FindAll<NBackButton>(screen).FirstOrDefault(Clickable);
                    if (back == null)
                    {
                        return false;
                    }
                    back.ForceClick();
                    return true;
                }
            }
            return false;
        }
    }
}
