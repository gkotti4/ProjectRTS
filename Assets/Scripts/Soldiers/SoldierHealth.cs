using System;
using UnityEngine;

/// -----------------------------------------------------------------------------
/// SoldierHealth
/// -----------------------------------------------------------------------------
///
/// Owns individual soldier health, armor, damage intake, healing, and death events.
/// Does not know about squads, UI, animation, or combat behavior beyond applying
/// damage and notifying listeners when health changes or death occurs.
///
/// Design role:
/// Pure individual health/death state.
///
public class SoldierHealth : MonoBehaviour
{
    public event Action<SoldierHealth> OnHealthChanged;
    public event Action<SoldierHealth, int> OnDamaged;
    public event Action<SoldierHealth> OnDied;

    private int currentHealth;
    private int maxHealth;
    private int armor;
    private float regenerationPerSecond;
    private float healingMultiplier = 1f;
    private float regenerationRemainder;

    private bool isDead = false;

    public bool IsAlive => !isDead && currentHealth > 0;
    public int CurrentHealth => Mathf.Max(0, currentHealth);
    public int MaxHealth => maxHealth;
    public int Armor => armor;

    public float HealthPercent =>
        maxHealth > 0 ? (float)CurrentHealth / maxHealth : 0f;

    public void Initialize(HealthStats stats, int resolvedArmor = 0)
    {
        maxHealth = Mathf.Max(1, stats.maxHealth);
        armor = Mathf.Max(0, resolvedArmor);
        currentHealth = maxHealth;
        regenerationPerSecond = Mathf.Max(0f, stats.healthRegenerationPerSecond);
        healingMultiplier = Mathf.Max(0f, stats.healingReceivedMultiplier);
        regenerationRemainder = 0f;
        isDead = false;
        OnHealthChanged?.Invoke(this);
    }

    public void ApplyStats(
        HealthStats stats,
        int resolvedArmor,
        bool preserveHealthPercent = true)
    {
        float previousPercent = HealthPercent;
        maxHealth = Mathf.Max(1, stats.maxHealth);
        armor = Mathf.Max(0, resolvedArmor);

        regenerationPerSecond = Mathf.Max(0f, stats.healthRegenerationPerSecond);
        healingMultiplier = Mathf.Max(0f, stats.healingReceivedMultiplier);

        if (!IsAlive)
            currentHealth = 0;
        else if (preserveHealthPercent)
            currentHealth = Mathf.Clamp(Mathf.RoundToInt(maxHealth * previousPercent), 1, maxHealth);
        else
            currentHealth = Mathf.Clamp(currentHealth, 1, maxHealth);

        OnHealthChanged?.Invoke(this);
    }

    /// <summary>
    /// Applies damage and returns the actual health removed after armor and overkill
    /// capping. Callers can use this value for battle contribution/stat tracking
    /// without making SoldierHealth aware of attackers, squads, or game modes.
    /// </summary>
    public int TakeDamage(int rawDamage, int armorPiercingDamage = 0)
    {
        if (!IsAlive)
            return 0;

        int normalDamage = Mathf.Max(0, rawDamage - armor);
        int totalDamage = Mathf.Max(1, normalDamage + armorPiercingDamage);
        int appliedDamage = Mathf.Min(currentHealth, totalDamage);

        currentHealth -= appliedDamage;
        bool killed = currentHealth <= 0;
        if (killed) isDead = true;

        OnHealthChanged?.Invoke(this);
        OnDamaged?.Invoke(this, appliedDamage);
        if (killed) OnDied?.Invoke(this);

        return appliedDamage;
    }

    public void Heal(int amount)
    {
        if (!IsAlive || currentHealth >= maxHealth || amount <= 0) return;
        ApplyHealing(Mathf.RoundToInt(amount * healingMultiplier));
    }

    /// <summary>Explicit full recovery for debug/reset tools; does not resurrect.</summary>
    public void RestoreFullHealth() => ApplyHealing(maxHealth);

    void ApplyHealing(int amount)
    {
        if (amount <= 0 || !IsAlive || currentHealth >= maxHealth) return;
        currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
        OnHealthChanged?.Invoke(this);
    }

    public void TickRegeneration(float dt)
    {
        if (!IsAlive || currentHealth >= maxHealth)
        {
            regenerationRemainder = 0f;
            return;
        }
        regenerationRemainder += Mathf.Max(0f, dt) * regenerationPerSecond * healingMultiplier;
        int whole = Mathf.FloorToInt(regenerationRemainder);
        if (whole <= 0) return;
        regenerationRemainder -= whole;
        ApplyHealing(whole);
    }

    public void Kill()
    {
        if (!IsAlive) return;
        isDead = true;
        currentHealth = 0;
        OnHealthChanged?.Invoke(this);
        OnDied?.Invoke(this);
    }


}
