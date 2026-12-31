<script lang="ts">
  // The filed sailing plan in the trade window (doc 53 unit CL.33). `$lib/tacsim/sailingPlan` has its words.
  import type { GameApp } from "$lib/game.svelte";
  import type { SectionView } from "$lib/stores/portFeeds.svelte";
  import { planProfit } from "$lib/tacsim/planProfit";
  import { FLEET_FEED, type SailingPlan } from "$lib/tacsim/sailingPlan";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { type Act, whyOff } from "$lib/tacsim/squadFeeds";
  import PortSection from "./PortSection.svelte";

  let {
    app,
    view,
    plan,
    twice,
    onAct,
  }: {
    app: GameApp;
    /** `hulls` of `port.fleet`, and what it says of the plan. */
    view: SectionView;
    plan: SailingPlan;
    twice: SecondPress;
    /** Sends a command and reads the plan again. */
    onAct: (cmd: string) => void;
  } = $props();

  const refresh = (): void => app.portFeeds.refresh(FLEET_FEED, ["hulls"]);
  const profit = $derived(planProfit(plan.steps, app.tacsim.trade, app.tacsim.trade.stowage));
  const reasons = $derived(whyOff([...plan.acts, ...plan.steps.flatMap((step) => step.acts)]));

  // Who asked too often reads the plan without forecasts, and gets them once by asking again.
  $effect(() => {
    if (plan.forecastsFromUtc === null || view.state !== "data" || view.old) return;
    const now = view.frame["now_utc"];
    if (typeof now !== "number") return;
    const timer = setTimeout(refresh, Math.max(1, plan.forecastsFromUtc - now) * 1_000);
    return () => clearTimeout(timer);
  });

  function press(it: Act, names: string): void {
    if (it.command === null || (names && !twice.press(it.command, names))) return;
    onAct(it.command);
  }
</script>

{#snippet button(it: Act, names = "")}
  {@const armed = names !== "" && twice.armed(it.command, names)}
  <button type="button" class:armed disabled={it.disabled} title={it.command ?? it.reason ?? undefined} onclick={() => press(it, names)}>
    {armed ? `Confirm ${it.label}` : it.label}
  </button>
{/snippet}

<PortSection {view} onRefresh={refresh}>
  {#snippet children()}
    <div class="head">
      <strong class={plan.state} aria-label="sailing plan state">{plan.title}</strong>
      <div class="acts">
        {#each plan.acts as it (it.label)}{@render button(it, it.label === "Clear" ? plan.clearNames : "")}{/each}
        <button type="button" onclick={refresh}>Refresh</button>
      </div>
    </div>
    {#if plan.nextDue}<p>{plan.nextDue}</p>{/if}
    {#if profit}
      <p class="profit" class:loss={profit.netMinor < 0} aria-label="sailing plan profit">{profit.text}</p>
    {/if}
    {#each plan.steps as step (step.id)}
      <div class={["step", step.state === "held" && "held"]} role="group" aria-label={`order ${step.id}`}>
        <div>
          <strong>{step.head}</strong>
          <span class="state">{step.state}</span>
          <div class="sub">{step.where} · {step.why}</div>
          {#if step.forecast}<div class="sub">{step.forecast}</div>{/if}
        </div>
        <div class="acts">
          {#each step.acts as it (it.label)}{@render button(it, it.label === "Strike" ? step.strikeNames : step.moveNames[it.label])}{/each}
        </div>
      </div>
    {/each}
    {#each reasons as reason (reason)}<p class="sub">{reason}</p>{/each}
  {/snippet}
</PortSection>

<style>
  .head,
  .step {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .step {
    padding: 8px 10px;
    border: 1px solid rgba(90, 130, 160, 0.35);
    border-radius: 6px;
    background: rgba(12, 22, 34, 0.6);
  }
  .step.held {
    border-color: #d9a441;
  }
  .acts {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }
  .state,
  .sub {
    color: #9fb4c6;
    font-size: 0.82rem;
  }
  strong.paused,
  strong.held {
    color: #ffdf9e;
  }
  p {
    margin: 0;
    font-size: 0.86rem;
  }
  .profit {
    color: #66eecc;
  }
  .profit.loss {
    color: #ff9a8a;
  }
  button {
    padding: 4px 10px;
    border: 1px solid rgba(120, 160, 190, 0.5);
    border-radius: 6px;
    background: rgba(24, 40, 56, 0.9);
    color: inherit;
    cursor: pointer;
  }
  button.armed {
    border-color: #d9a441;
    color: #ffdf9e;
  }
  button:disabled {
    opacity: 0.5;
    cursor: default;
  }
</style>
