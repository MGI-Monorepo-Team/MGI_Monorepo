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
  .block-container {{ padding-top: 2rem; max-width: 1400px; }}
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
</style>
"""
