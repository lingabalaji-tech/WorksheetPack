export type Recipe = {
  grade:number; days:number; table:number; difficulty:string;
  mental:number; arithmetic:number; money:number; time:number; fractions:number; stories:number;
};
export type Question = { prompt:string; answer:number };

export function practice(recipe:Recipe,seed:number):Question[][] {
  let state=seed;
  const next=(cap:number)=>{
    state=(Math.imul(state,1664525)+1013904223)>>>0;
    return Math.floor(state * cap / 4294967296);
  };
  const level=recipe.difficulty==='Easy'?1:recipe.difficulty==='Hard'?3:2;
  const range=recipe.grade*level*5;
  return Array.from({length:recipe.days},()=>{
    const items:Question[]=[];
    for(let i=0;i<recipe.arithmetic;i++){
      const x=next(6+level*3)+1;
      items.push({prompt:recipe.table+' × '+x,answer:recipe.table*x});
    }
    for(let i=0;i<recipe.fractions;i++){
      const d=2+next(level+1), x=1+next(Math.floor(range/d));
      items.push({prompt:'1/'+d+' of '+(x*d),answer:x});
    }
    for(let i=0;i<recipe.stories;i++){
      const x=2+next(4*level),y=2+next(recipe.grade+2);
      items.push({prompt:x+' bags each hold '+y+' oranges. How many oranges in all?',answer:x*y});
    }
    for(let i=0;i<recipe.mental;i++){
      const x=1+next(range),y=1+next(range);
      items.push({prompt:x+' + '+y,answer:x+y});
    }
    for(let i=0;i<recipe.money;i++){
      const cost=1+next(range),change=1+next(range);
      items.push({prompt:'Spend ₹'+cost+' from ₹'+(cost+change)+'. Change in rupees?',answer:change});
    }
    for(let i=0;i<recipe.time;i++){
      const h=1+next(level*3),m=next(12)*5;
      items.push({prompt:'How many minutes in '+h+' h '+m+' min?',answer:h*60+m});
    }
    return items;
  });
}
