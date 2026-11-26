export const pointDescriptions = {
  p1: 'À frente do centro da cabeça do motorista, na altura dos ouvidos.',
  p2: 'À frente da orelha esquerda do motorista.',
  p3: 'Na posição da orelha esquerda do motorista.',
  p4: 'Atrás da orelha esquerda do motorista.',
  p5: 'No centro da cabeça do motorista, na altura dos ouvidos.',
  p6: 'À frente da orelha direita do motorista.',
  p7: 'Na posição da orelha direita do motorista.',
  p8: 'Atrás da orelha direita do motorista.',
  p9: 'Atrás do centro da cabeça do motorista, na altura dos ouvidos.',
  pa1: 'Na posição da orelha esquerda do passageiro.',
  pa2: 'No centro da cabeça do passageiro, na altura dos ouvidos.',
  pa3: 'Na posição da orelha direita do passageiro.',
} as const;
export type PointId = keyof typeof pointDescriptions;
export const driverPoints: PointId[] = ['p1','p2','p3','p4','p5','p6','p7','p8','p9'];
export const passengerPoints: PointId[] = ['pa1','pa2','pa3'];
