// Who is in the room (`tacsim.people`): the server sends it when somebody comes or goes.

import type { ObjRef, RoomView } from "./proto";

/** The pushed feed with the people of the reader's room. */
export const PEOPLE_FEED = "tacsim.people";

interface PeopleFrame {
  rooms: { room_id: string; contents: ObjRef[]; occupants: Record<string, string[]> }[];
  /** The rooms beside it with somebody whom the player sees there. They are not present: no talk and no figure. */
  next?: { name: string; contents: ObjRef[] }[];
}

/** The most names of one next room in the band. */
const NEXT_NAMES = 4;

/** `view` with the people that a frame has for its room, or null when it has nothing for it, as after a look at a room elsewhere. */
export function withPeople(view: RoomView | null, data: unknown): RoomView | null {
  const row = (data as PeopleFrame | null)?.rooms?.find((room) => room.room_id === view?.id);
  if (!view || !row) return null;
  return { ...view, contents: row.contents, ambient: { ...view.ambient, occupants: row.occupants } };
}

/** Who is in the next rooms, in one line, or null with nobody there or a frame of another room than `roomId`. */
export function nextRoomsLine(data: unknown, roomId: string | undefined): string | null {
  const frame = data as PeopleFrame | null;
  if (!frame?.next?.length || frame.rooms[0]?.room_id !== roomId) return null;
  const rooms = frame.next.map(({ name, contents }) => {
    const names = contents.slice(0, NEXT_NAMES).map((one) => one.name);
    if (contents.length > NEXT_NAMES) names.push(`+${contents.length - NEXT_NAMES} more`);
    return `${name} (${names.join(", ")})`;
  });
  return `${rooms.length > 1 ? "Next rooms" : "Next room"}: ${rooms.join(", ")}`;
}
