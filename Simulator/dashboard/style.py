"""Colors and CSS from the Figma file (FTUE journey / Frontend Simulation Design Prototype)."""
BLUE = "#3563E9"     # setup A, primary button, lines
AMBER = "#E58A2B"    # setup B
INK = "#1F2937"
MUTED = "#6B7280"
BORDER = "#E5E7EB"
GRID = "#EEF0F4"
GREEN = "#2E7D46"
TIER_LINE = "#3E8E5A"

CSS = f"""
<style>
  .stApp {{ background: #F5F7FB; }}
  [data-testid="stSidebar"] {{ background: #FFFFFF; border-right: 1px solid {BORDER}; }}
  [data-testid="stSidebar"] [data-testid="stSidebarContent"] {{ padding-bottom: 0; }}
  .block-container {{ padding: 2rem 2.2rem 2rem; max-width: none; }}
  .brand {{ font-weight: 700; letter-spacing: .02em; color: {INK}; font-size: .95rem; }}
  .brand-sub {{ color: {MUTED}; font-size: .78rem; margin-bottom: .6rem; }}
  .setup-tag {{ display: inline-block; font-size: .68rem; font-weight: 600; color: {BLUE};
               background: #EAF0FE; border-radius: 4px; padding: 2px 8px; margin-bottom: .3rem; }}
  .setup-tag.setup-b {{ color: #B4610F; background: #FDF1E3; }}
  /* the wrapper is what can stick: its parent is the whole sidebar column */
  [data-testid="stVerticalBlockBorderWrapper"]:has(> .st-key-run-bar) {{ position: sticky; bottom: 0; z-index: 5;
      background: #FFFFFF; padding: .6rem 0 .8rem; border-top: 1px solid {BORDER}; }}
  [data-testid="stHeader"] {{ display: none; }}
  h1.page-title {{ font-size: 1.7rem; font-weight: 700; color: {INK}; padding: 0; margin: 0 0 .35rem; }}
  .run-line {{ color: {MUTED}; font-size: .82rem; margin-bottom: 1rem; }}
  .chip {{ background: #EAF0FE; color: {BLUE}; border-radius: 4px; padding: 2px 8px; margin-right: 6px;
          font-weight: 500; }}
  .cards {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(160px, 1fr)); gap: 12px; margin-bottom: 1.1rem; }}
  .cards.three {{ grid-template-columns: repeat(3, minmax(0, 1fr)); }}
  .card {{ background: #FFFFFF; border: 1px solid {BORDER}; border-radius: 10px; padding: 12px 14px; min-width: 0; }}
  .card .label {{ font-size: .66rem; font-weight: 600; letter-spacing: .05em; color: {MUTED}; text-transform: uppercase; }}
  .card .value {{ font-size: 1.35rem; font-weight: 700; color: {INK}; margin: 2px 0; white-space: nowrap;
                 overflow: hidden; text-overflow: ellipsis; }}
  .card .sub {{ font-size: .74rem; color: {MUTED}; }}
  .card.pass {{ background: #EDF7EF; border-color: #CFE8D6; }}
  .card.pass .value {{ color: {GREEN}; }}
  .card.fail {{ background: #FDEDED; border-color: #F5C6C6; }}
  .card.fail .value {{ color: #B42318; }}
  .chart-title {{ font-weight: 600; font-size: .92rem; color: {INK}; }}
  .chart-sub {{ font-size: .72rem; color: {MUTED}; margin-bottom: -.4rem; }}
  [data-testid="stVerticalBlockBorderWrapper"]:has(> [class*="st-key-chartcard-"]) {{ background: #FFFFFF;
      border-radius: 10px; border-color: {BORDER}; }}
  .footer {{ color: {MUTED}; font-size: .72rem; margin-top: .4rem; }}
  .stale {{ background: #FFF6E5; border: 1px solid #F6D9A8; color: #8A5300; border-radius: 8px;
            padding: 6px 12px; font-size: .8rem; margin-bottom: .8rem; display: inline-block; }}
  .stale-dot {{ color: #8A5300; font-size: .74rem; margin-bottom: .3rem; }}
  [data-testid="stPopoverButton"] {{ min-width: max-content; }}
  [data-testid="stPopoverButton"] p {{ white-space: nowrap !important; word-break: keep-all !important; }}
</style>
"""
