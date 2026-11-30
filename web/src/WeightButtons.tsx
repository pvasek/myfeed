export type Weight = 'Boost' | 'Normal' | 'Mute';

/** Boost or Mute. Pressing the one that is set takes it back. */
export function WeightButtons({ name, weight, onChange }: { name: string; weight: Weight | null; onChange: (weight: Weight | null) => void }) {
  return (
    <span role="group" aria-label={`Weight of ${name}`} className="weights">
      {(['Boost', 'Mute'] as const).map((w) => (
        <button key={w} type="button" className={`btn small${weight === w ? ' on' : ''}`} aria-pressed={weight === w} onClick={() => onChange(weight === w ? null : w)}>{w}</button>
      ))}
    </span>
  );
}
