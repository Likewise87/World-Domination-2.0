using System;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace TSA_WorldDomination
{
    /// <summary>
    /// Movable slate Proceed? dialog for establish radius preview (Go back / Continue).
    /// Look matches <see cref="Dialog_WdWorldDebug"/> dash buttons; force-pauses like conquest dialogs.
    /// </summary>
    [StaticConstructorOnStartup]
    public class Dialog_EstablishRadiusProceed : Window
    {
        private static readonly Color NavSlateFill = new Color(0.16f, 0.18f, 0.22f, 0.92f);
        private static readonly Color NavBtnBgHover = new Color(0.22f, 0.26f, 0.32f, 0.96f);
        private static readonly Color NavBtnBgPress = new Color(0.12f, 0.14f, 0.17f, 0.96f);
        private static readonly Color NavBtnOutline = new Color(0.55f, 0.62f, 0.72f, 0.42f);
        private static readonly Color NavBtnOutlineHover = new Color(0.78f, 0.84f, 0.92f, 0.72f);

        private static readonly Texture2D IconGoBack =
            ContentFinder<Texture2D>.Get("UI/Designators/Cancel", false) ?? TexButton.CloseXSmall;
        private static readonly Texture2D IconContinue =
            Widgets.CheckboxOnTex ?? TexButton.Plus;

        private const float BtnH = 36f;
        private const float IconSize = 26f;
        private const float IconPad = 8f;
        private const float IconTextGap = 6f;

        private readonly Action onGoBack;
        private readonly Action onContinue;
        private bool choiceMade;

        // Title + yellow pause banner + Go back / Continue (was 108 before pause line).
        public override Vector2 InitialSize => new Vector2(320f, 136f);

        public Dialog_EstablishRadiusProceed(Action onGoBack, Action onContinue)
        {
            this.onGoBack = onGoBack;
            this.onContinue = onContinue;
            doCloseButton = false;
            doCloseX = true;
            draggable = true;
            // Match conquest / outpost-selection: pause + block colony / speed chrome around the window.
            absorbInputAroundWindow = true;
            forcePause = true;
            closeOnClickedOutside = false;
            // Still allow world camera pan/zoom while paused.
            preventCameraMotion = false;
            optionalTitle = null;
        }

        protected override void SetInitialSizeAndPosition()
        {
            Vector2 size = InitialSize;
            float x = (UI.screenWidth - size.x) * 0.5f + 250f;
            float y = UI.screenHeight * 0.38f;
            windowRect = new Rect(x, y, size.x, size.y).Rounded();
        }

        public override void PreClose()
        {
            base.PreClose();
            if (!choiceMade)
                onGoBack?.Invoke();
        }

        public override void DoWindowContents(Rect inRect)
        {
            float y = inRect.y;
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(
                new Rect(inRect.x, y, inRect.width, Outpost_Dialog_UI.DialogTitleHeight),
                "TSA_WD_Establish_PreviewProceed".Translate());
            Text.Anchor = TextAnchor.UpperLeft;
            y += Outpost_Dialog_UI.DialogTitleRowAdvance;

            Outpost_Dialog_UI.DrawGamePausedLabel(ref y, inRect.width, inRect.x);

            float gap = 8f;
            float btnW = (inRect.width - gap) * 0.5f;
            Rect goBackRect = new Rect(inRect.x, y, btnW, BtnH);
            Rect continueRect = new Rect(inRect.x + btnW + gap, y, btnW, BtnH);

            DrawSlateButton(goBackRect, "TSA_WD_Establish_PreviewGoBack".Translate(), IconGoBack, () =>
            {
                choiceMade = true;
                onGoBack?.Invoke();
                Close(doCloseSound: false);
            });
            DrawSlateButton(continueRect, "TSA_WD_Establish_PreviewContinue".Translate(), IconContinue, () =>
            {
                choiceMade = true;
                onContinue?.Invoke();
                Close(doCloseSound: false);
            });
        }

        private static void DrawSlateButton(Rect r, string label, Texture2D icon, Action onClick)
        {
            bool mouseOver = Mouse.IsOver(r);
            bool pressed = mouseOver && Input.GetMouseButton(0);
            Color bg = pressed ? NavBtnBgPress : mouseOver ? NavBtnBgHover : NavSlateFill;
            Widgets.DrawBoxSolid(r, bg);
            GUI.color = mouseOver ? NavBtnOutlineHover : NavBtnOutline;
            Widgets.DrawBox(r, 1);
            GUI.color = Color.white;

            float textLeft = r.x + IconPad;
            if (icon != null)
            {
                Rect iconRect = new Rect(
                    r.x + IconPad,
                    r.y + (r.height - IconSize) * 0.5f,
                    IconSize,
                    IconSize);
                Widgets.DrawTextureFitted(iconRect, icon, 1f);
                textLeft = r.x + IconPad + IconSize + IconTextGap;
            }

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            float labelW = Mathf.Max(0f, r.xMax - textLeft - 4f);
            Widgets.Label(new Rect(textLeft, r.y, labelW, r.height), label.Truncate(labelW));
            Text.Anchor = TextAnchor.UpperLeft;

            if (Widgets.ButtonInvisible(r))
            {
                SoundDefOf.Click.PlayOneShotOnCamera();
                onClick?.Invoke();
            }
        }
    }
}
