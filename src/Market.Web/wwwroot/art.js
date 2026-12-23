const label=(s,y=60,color='#fff',size=12)=>`<text x="60" y="${y}" text-anchor="middle" font-size="${size}" font-weight="900" font-family="Georgia, serif" fill="${color}">${s}</text>`;
const milk=`<path d="M38 28 52 12h29L70 28v66H38" fill="#fafafa"/><path d="M70 28 81 12v76l-11 6" fill="#bed9e3"/><path fill="#3784c8" d="M38 28 52 12h29L70 28ZM38 66q14 9 32 0v28H38"/><path fill="#245d9f" d="M70 66l11-7v29l-11 6M51 12V6h30v6"/><ellipse cx="54" cy="20" rx="7" ry="4" fill="#fff"/><g transform="translate(-6)">${label('Milk',53,'#285fa2',13)}${label('1 L',86,'#fff',8)}</g>`;
const bottle=(body,cap,band,word)=>`<path fill="${body}" d="M51 15v12q-11 13-11 23v36q0 8 8 8h24q8 0 8-8V50q0-10-11-23V15"/><rect x="49" y="6" width="22" height="11" rx="3" fill="${cap}"/><path d="M40 46h40v32H40" fill="${band}"/>${label(word,66,cap,11)}<path d="M55 26q-11 15-10 20v37" fill="none" stroke="white" stroke-width="4" opacity=".35"/>`;
const bag=(base,band,name)=>`<path d="M31 9h58l-4 43 5 42H30l5-42Z" fill="${base}"/><path d="M31 14h58m-59 74h60" stroke="#000" opacity=".13" stroke-width="3"/><circle cx="60" cy="49" r="23" fill="${band}"/>${label(name,53,'#fff',14)}<path d="M36 18l3 30-4 35 9-30Z" fill="#fff" opacity=".2"/>`;
const loaf=`<g transform="rotate(-27 60 55)"><rect x="12" y="27" width="96" height="54" rx="26" fill="#ca6a20"/><rect x="12" y="24" width="96" height="49" rx="25" fill="#f0a54a"/><path d="M35 26q18 20 5 34l-9-31M56 24q18 20 5 34l-9-34M77 24q18 20 5 34l-9-34" fill="#ffe1a0"/></g>`;
const art={
  milk, bread:loaf, juice:bottle('#ffac20','#155a45','#fff4cb','Oro')+'<circle cx="60" cy="51" r="7" fill="#ff9700"/>',
  water:bottle('#bbe3f5','#2279aa','#f5fdff','Aqua'), oil:bottle('#ffcf3a','#00684c','#fffce0','Sun'),
  rice:bag('#f8f4e7','#317c66','Rice'),chips:bag('#ffc043','#dd4227','Chips'),
  yogurt:'<path d="M24 37h72L85 89H35" fill="#fff"/><ellipse cx="60" cy="36" rx="38" ry="9" fill="#236fbb"/><path d="M28 53h64l-5 24H33Z" fill="#329bd0"/>'+label('Yogurt',69),
  cola:'<rect x="38" y="14" width="44" height="78" rx="8" fill="#d93836"/><path d="M39 16h42M39 91h42" stroke="#bfc3c8" stroke-width="4"/><path d="M79 30 39 58v12l40-26" fill="#f25744"/>'+label('Cola',59,'white',18),
  cocoa:'<g transform="rotate(14 60 50)"><path d="M36 9h48v84H36" fill="#673a34"/><path d="M36 26h48v55H36" fill="#4c2d41"/>'+label('Cacao',53,'#ffda90',14)+label('72%',68,'#edc88e',8)+'</g>',
  roll:'<path d="M10 78Q5 15 60 20q55-5 50 58L84 63q-24-18-48 0" fill="#f5b243"/><path d="M46 18h28l-5 42H51ZM20 34l17-11 9 38-12 7Zm80 0L83 23l-9 38 12 7Z" fill="#db8129"/>',
  tea:'<path d="M27 27h66v60H27" fill="#2d7158"/><path d="M27 27 43 16h62L93 27" fill="#63a16e"/><path d="M93 27l12-11v59L93 87" fill="#124f3d"/><circle cx="60" cy="55" r="22" fill="#124f3d"/>'+label('Tea',61,'#f5d089',19),
  box:'<path d="m60 12 39 21-39 21-39-21" fill="#ffdb9d"/><path d="m60 54 39-21v42L60 96" fill="#ba8352"/><path d="M21 33l39 21v42L21 75" fill="#e8ae67"/><path d="m36 25 38 21v17l10-5V41L46 20" fill="#fff2c9"/>'
};
export const picture = key => `<svg aria-hidden="true" viewBox="0 0 120 108" class="picture"><ellipse cx="60" cy="94" rx="32" ry="5" fill="#24352d" opacity=".08"/>${art[key]||art.box}</svg>`;
