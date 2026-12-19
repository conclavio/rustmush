// Automated surface/belt mining doctrine (Class I)
fn think(v, c) {
    for row in v.contacts {
        if row.relation == "hostile" && row.range_m < 2500 {
            hold();
            trace("miner_threat_evade");
            return;
        }
    }
    trace("miner_cycle_clear");
}
