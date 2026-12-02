using ICR.Domain.Model.FederationAggregate;
using ICR.Domain.Model.MinisterAggregate;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace ICR.Domain.Model.ChurchAggregate
{
    [Table("church")]
    public class Church: BasicModel
    {
        [Key]
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public Address Address { get; set; } = null!;
        [ForeignKey("FederationId")]
        public long FederationId { get; set; }
        public Federation? Federation { get; set; }

        [ForeignKey("MinisterId")]
        public long? MinisterId { get; set; }
        public Minister? Minister { get; set; }

        // Soft Delete - Igrejas nunca são excluídas fisicamente, apenas desativadas
        // Isso preserva o histórico de repasses e dados financeiros
        public bool IsActive { get; private set; } = true;

        //adicionei agora
        protected Church() { }

        public Church(string name, Address address, long federationId, long? ministerId = null)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Address = address ?? throw new ArgumentNullException(nameof(address));
            FederationId = federationId;
            MinisterId = ministerId;
            IsActive = true;
        }

        public void SetName(string newName)
        {
            if (string.IsNullOrWhiteSpace(newName))
                throw new ArgumentException("Name cannot be empty", nameof(newName));
            Name = newName;
        }

        public void SetAddress(Address address)
        {
            // Address valida os campos obrigatórios no seu construtor. Não é correto
            // exigir todas as propriedades aqui: Id é técnico e vários campos do
            // endereço (por exemplo, complemento e CEP) são opcionais.
            Address = address ?? throw new ArgumentNullException(nameof(address));
        }

        public void SetFederationId(long federationId)
        {
            FederationId = federationId;
        }

        public void SetMinisterId(long? ministerId)
        {
            MinisterId = ministerId;
        }

        public void Deactivate()
        {
            IsActive = false;
        }

        public void Activate()
        {
            IsActive = true;
        }
    }
    



}
