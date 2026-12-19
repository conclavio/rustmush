// Patrol picket interception doctrine (Class I)
fn think(v, c) {
    for row in v.contacts {
        if row.relation == "hostile" && row.reads_dead != true {
            emcon(true);
            lock(row.id);
            trace("picket_lock_hostile");
            return;
        }
    }
    hold();
}
