import React from 'react';
import DelveWindow from './index';

// Example usage of the DelveWindow component
const DelveWindowExample: React.FC = () => {
  // Sample items that would be available for templating
  const sampleItems = [
    {
      id: 'clothcap',
      name: 'Cloth Cap',
      model: 822,
      level: 5,
      object_type: 32, // Cloth armor
      dps_af: 12,
      spd_abs: 0,
      count: 1,
      // Add some bonus properties like a real DAoC item
      'Bonus0Type': 1, // Strength
      'Bonus0': 3,
      'Bonus1Type': 10, // Max Health
      'Bonus1': 12,
    },
    {
      id: 'ironhelm',
      name: 'Iron Helm',
      model: 93,
      level: 15,
      object_type: 36, // Plate armor
      dps_af: 51,
      spd_abs: 19,
      count: 1,
      'Bonus0Type': 1, // Strength
      'Bonus0': 7,
      'Bonus1Type': 3, // Constitution
      'Bonus1': 7,
      'Bonus2Type': 13, // Crush resist
      'Bonus2': 2,
    },
    {
      id: 'magicdagger',
      name: 'Enchanted Dagger',
      model: 25,
      level: 20,
      object_type: 4, // Thrust weapon
      dps_af: 164,  // DPS * 10
      spd_abs: 26,  // Speed * 10
      damage_type: 3, // Thrust damage
      count: 1,
      'Bonus0Type': 2, // Dexterity
      'Bonus0': 9,
      'Bonus1Type': 4, // Quickness
      'Bonus1': 9,
      'Bonus2Type': 23, // Critical Strike skill
      'Bonus2': 3,
    }
  ];

  // Sample text with various template types (like WoW chat linking)
  const sampleText = `Welcome to the delve! You've discovered several interesting items:

First, there's this [item:clothcap] that's perfect for starting mages. It provides some basic protection and a small health boost.

For warriors, this [item:ironhelm] offers much better protection with its heavy plate construction and resistance bonuses.

And for rogues and infiltrators, this [item:magicdagger] is an excellent choice with its high damage per second and critical strike enhancement.

[player:Merlin] told me that [spell:Fireball] is one of the most effective spells for dealing with multiple enemies at once. You can learn it from [player:Gandalf] who specializes in fire magic.

The [spell:Heal] spell is essential for group play, especially when combined with protective gear like the [item:ironhelm].

You might also find references to items that don't exist, like this [item:nonexistentitem] which will show up in red to indicate it's missing from our database.

The system supports multiple template types in the same sentence: [player:Arthur] recommends using [spell:Powershot] with the [item:magicdagger] for maximum effectiveness!`;

  return (
    <DelveWindow 
      text={sampleText}
      items={sampleItems}
    />
  );
};

export default DelveWindowExample; 