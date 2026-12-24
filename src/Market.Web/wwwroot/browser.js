const strings=await fetch('strings.txt');
if(!strings.ok)throw new Error('Language file unavailable.');
window.NarinWords=await strings.text();
await import('./app.js');
