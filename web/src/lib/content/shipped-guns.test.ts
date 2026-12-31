import { describe, expect, it, vi } from "vitest";
import type { ContentStudioResponse, JsonValue } from "../proto";
import { healGroundWeaponPack } from "./ground-weapon-audit";
import { mayMissReferences, readServerGunPacks, studioGunCatalog } from "./shipped-guns";
import { emptyCatalog } from "./store";

const PACKS = [
  { id: "tacsim.pack.dray", repo_path: "units/dray.json" },
  { id: "tacsim.pack.he_105", repo_path: "ammunition/he_105.json" },
  { id: "tacsim.pack.cannon_105", repo_path: "weapons/cannon_105.json" },
  { id: "tacsim.pack.space_fits", repo_path: "space/fits.json" },
  { id: "tacsim.pack.space_mounts", repo_path: "space/mounts.json" },
];

describe("the server's gun packs", () => {
  it("reads the gun, ammunition and mount packs, and says when it could not", async () => {
    const request = vi.fn(
      async (req: { op: string; id?: string }): Promise<ContentStudioResponse> => ({
        status: "document",
        id: req.id ?? "",
        repo_path: "",
        latched_version: null,
        retired: false,
        content: { manifest: { id: req.id ?? "" } },
      }),
    );
    const read = await readServerGunPacks({ request }, PACKS);
    expect(read.unread).toBe(false);
    expect(read.docs.map((d) => (d as { manifest: { id: string } }).manifest.id)).toEqual([
      "tacsim.pack.he_105",
      "tacsim.pack.cannon_105",
      "tacsim.pack.space_mounts",
    ]);

    request.mockResolvedValueOnce({ status: "error", code: "timeout", message: "No answer." });
    expect(await readServerGunPacks({ request }, PACKS)).toEqual({ docs: [], unread: true });
  });

  it("leaves a reference alone when the gun requires a pack that nobody here has seen", () => {
    const gun = (requires: string): JsonValue => ({
      manifest: { id: "tacsim.pack.cannon_120", requires: [{ id: requires, version: 1 }] },
      entries: {
        "tacsim.weapon.cannon_120": {
          kind: "weapon",
          def: {
            label: "120 mm cannon",
            delivery: "direct",
            ammunition: "tacsim.ammunition.he_120",
            bands: [{ max_range_cm: 100000, dispersion_mrad: 4 }],
            cycle_ms: 10000,
            burst_rounds: 1,
            muzzle_speed_cms: 100000,
            heat_per_shot: 0,
          },
        },
      },
    });
    const guns = studioGunCatalog(emptyCatalog(), []);
    // A pack published live and never merged is in no list, but the loader has it.
    const live = gun("tacsim.pack.he_120");
    expect(mayMissReferences(live, guns)).toBe(true);
    expect(healGroundWeaponPack(live, [], guns)).toMatchObject({ changed: false, doc: live });
    const stray = gun("tacsim.pack.he_105");
    expect(mayMissReferences(stray, guns)).toBe(false);
    expect(healGroundWeaponPack(stray, [], guns).ammoRefsRepaired).toBe(1);
  });
});
