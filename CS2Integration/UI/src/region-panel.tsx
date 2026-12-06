import { CSSProperties } from "react";
import { bindValue, trigger, useValue } from "cs2/api";
import { Button } from "cs2/ui";

// Must match RegionUISystem.cs.
const GROUP = "RegionsCS2Integration";
// What the region means for the loaded city, as JSON (RegionView), or "" when the city is in no region.
const view$ = bindValue<string>(GROUP, "view", "");
// One line about the city's region: "in no region", "city X of region Y", or why it could not be worked out.
const status$ = bindValue<string>(GROUP, "status", "");
// Whether the panel is open (kept in C# so a test command can open it).
const panelOpen$ = bindValue<boolean>(GROUP, "panelOpen", false);

interface NeighbourView { cityId: string; name: string; population: number | null; seq: number; gameDays: number | null; links: string[]; }
interface GoodView { good: string; use: number | null; output: number | null; bestFrom: string | null; bestPrice: number | null; worldPrice: number | null; sellers: string[]; }
interface RegionView { regionId: string; cityId: string; cityName: string; gameDays: number; neighbours: NeighbourView[]; goods: GoodView[]; problems: string[]; }

const panelStyle: CSSProperties = {
    position: "absolute", top: "100%", left: 0, marginTop: "6rem", width: "560rem", maxHeight: "640rem", overflowY: "scroll",
    padding: "10rem 12rem", borderRadius: "4rem", backgroundColor: "rgba(24, 33, 41, 0.94)", color: "white",
    fontSize: "var(--fontSizeS)", pointerEvents: "auto",
};
const head: CSSProperties = { fontSize: "var(--fontSizeL)", fontWeight: "bold", marginBottom: "4rem" };
const sub: CSSProperties = { fontSize: "var(--fontSizeM)", fontWeight: "bold", margin: "10rem 0 4rem" };
const muted: CSSProperties = { color: "rgba(255,255,255,0.6)" };
const row: CSSProperties = { display: "flex", padding: "2rem 0", borderBottom: "1rem solid rgba(255,255,255,0.08)" };
const cell = (w: string, right = false): CSSProperties => ({ width: w, textAlign: right ? "right" : "left", paddingRight: "6rem" });

const n = (x: number | null | undefined, d = 0) => x == null ? "–" : x.toLocaleString(undefined, { maximumFractionDigits: d, minimumFractionDigits: d });

function parse(json: string): RegionView | null {
    if (!json) return null;
    try { return JSON.parse(json) as RegionView; } catch { return null; }
}

export const RegionButton = () => {
    const open = useValue(panelOpen$);
    const setOpen = (_: boolean) => trigger(GROUP, "togglePanel");
    const json = useValue(view$);
    const status = useValue(status$);
    const view = parse(json);
    // Goods the city uses, cheapest-from-the-region first.
    const goods = (view?.goods ?? []).filter(g => (g.use ?? 0) > 0)
        .sort((a, b) => Number(!!a.bestFrom?.startsWith("world")) - Number(!!b.bestFrom?.startsWith("world")) || a.good.localeCompare(b.good));
    return (
        <div style={{ position: "relative" }}>
            <Button variant="flat" onSelect={() => setOpen(!open)} style={{ padding: "6rem 10rem", color: "white", backgroundColor: open ? "rgba(48, 140, 200, 0.85)" : "rgba(24, 33, 41, 0.85)", borderRadius: "4rem" }}>
                Region
            </Button>
            {open && (
                <div style={panelStyle}>
                    <div style={head}>{view ? `${view.cityName}: region ${view.regionId}` : "Region"}</div>
                    <div style={muted}>{status}</div>
                    {view && <>
                        <div style={muted}>Modelled prices for planning: nothing is changed in the game yet.</div>
                        <div style={sub}>Neighbours</div>
                        {view.neighbours.length === 0 && <div style={muted}>No other city in the region has figures yet: load and save them once.</div>}
                        {view.neighbours.map(nb => (
                            <div key={nb.cityId} style={row}>
                                <div style={cell("40%")}>{nb.name}</div>
                                <div style={cell("25%", true)}>{n(nb.population)} people</div>
                                <div style={cell("35%")}>{nb.links.length ? nb.links.join(", ") : "not linked directly"}</div>
                            </div>
                        ))}
                        <div style={sub}>Goods this city uses, per day</div>
                        <div style={{ ...row, ...muted }}>
                            <div style={cell("24%")}>Good</div><div style={cell("16%", true)}>Uses</div><div style={cell("16%", true)}>Makes</div>
                            <div style={cell("26%")}>Cheapest from</div><div style={cell("9%", true)}>Price</div><div style={cell("9%", true)}>World</div>
                        </div>
                        {goods.map(g => (
                            <div key={g.good} style={row}>
                                <div style={cell("24%")}>{g.good}</div>
                                <div style={cell("16%", true)}>{n(g.use)}</div>
                                <div style={cell("16%", true)}>{n(g.output)}</div>
                                <div style={cell("26%")}>{g.bestFrom ?? "–"}</div>
                                <div style={cell("9%", true)}>{n(g.bestPrice, 1)}</div>
                                <div style={cell("9%", true)}>{n(g.worldPrice, 1)}</div>
                            </div>
                        ))}
                        {view.problems.length > 0 && <>
                            <div style={sub}>Problems</div>
                            {view.problems.map((p, i) => <div key={i} style={muted}>{p}</div>)}
                        </>}
                    </>}
                </div>
            )}
        </div>
    );
};
