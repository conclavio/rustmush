// Convoy escort point-defense doctrine (Class I)
fn think(v, c) {
    let foe = ();
    for row in v.contacts {
        if row.relation == "hostile" && row.reads_dead != true {
            foe = row.id;
            break;
        }
    }
    if foe != () {
        lock(foe);
        for w in v.weapons {
            let m = space_mount(v, w.id);
            if m != () && m.state == "ready" && m.mode == "offence" {
                fire(w.id, 1);
            }
        }
        trace("escort_engage");
    }
}
