// Who is in the room (`tacsim.people`): the server sends it when somebody comes or goes.

import type { ObjRef, RoomView } from "./proto";

/** The pushed feed with the people of the reader's room. */
export const PEOPLE_FEED = "tacsim.people";

interface PeopleFrame {
  rooms: { room_id: string; contents: ObjRef[]; occupants: Record<string, string[]> }[];
}

/** `view` with the people that a frame has for its room, or null when it has nothing for it, as after a look at a room elsewhere. */
export function withPeople(view: RoomView | null, data: unknown): RoomView | null {
  const row = (data as PeopleFrame | null)?.rooms?.find((room) => room.room_id === view?.id);
  if (!view || !row) return null;
  return { ...view, contents: row.contents, ambient: { ...view.ambient, occupants: row.occupants } };
}
