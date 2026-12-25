// Every picture of the web client. `captures.test.ts` holds their ids to `docs/interface/screens.json`.
import type { Capture } from "../hand";
import { AROUND } from "./around";
import { DESKS } from "./desks";
import { SCREENS } from "./screens";
import { STUDIO } from "./studio";
import { TRADE } from "./trade";

export const CAPTURES: Capture[] = [...AROUND, ...SCREENS, ...TRADE, ...DESKS, ...STUDIO];
